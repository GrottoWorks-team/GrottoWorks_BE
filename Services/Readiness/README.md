# Readiness Service

Checklist sẵn sàng của từng khu vực, kết quả kiểm tra, công việc khắc phục, xác nhận / mở lại (owner: Vũ — spec §5.3,
tag `Readiness`). Trạng thái: F-RDY-02..06 — S6..S8 (làm 27/10).

## Kiến trúc

### Scope replication qua RabbitMQ

Khi `TaskEvents:Enabled=true`, Readiness nhận `PlanningScopeSnapshot` tại `readiness-planning-scopes` và `TaskScopeSnapshot` tại `readiness-task-snapshots`. Snapshot Task chứa scope cha để tạo projection còn thiếu; cập nhật corrective checklist vẫn đi qua `ApplyTaskSnapshotHandler` hiện có. Inbox và mọi thay đổi nằm trong cùng transaction. Advisory lock theo Season phối hợp hai queue; parent source version mới hơn không bị snapshot Task cũ ghi đè.

Producer mới chưa được bật tự động. Backfill/reconciliation và cutover HTTP tiếp tục là bước riêng sau khi mọi phía nhận sẵn sàng. Snapshot kỹ thuật không thay thế integration event nghiệp vụ.

```
Services/Readiness/
├── Readiness.Domain/          # Checklists (ReadinessChecklist, ReadinessItem), Scope (work_area_scope, task_projection)
├── Readiness.Contracts/       # Event contract-first: readiness.item.failed, readiness.area.ready, readiness.area.reopened
├── Readiness.Application/     # Handler thường (không MediatR), WorkAreaAccess, ChecklistLoader, CorrectiveTaskSync
├── Readiness.Infrastructure/  # EF Core + Npgsql (readiness_db), store, migration
└── Readiness.Api/             # Minimal API + BuildingBlocks.Web/Security
tests/Readiness.UnitTests/     # xUnit + FluentAssertions, fake store (không cần DB)
```

Cùng khuôn với Resource: `DomainRuleException(code, kind)` → `DomainRuleTranslationMiddleware` (422/409/404/403/400/412),
enum `SNAKE_CASE_UPPER`, optimistic concurrency bằng `xmin` (`If-Match` hoặc `version` trong body).

## Chạy local

`dotnet run --project Services/Readiness/Readiness.Api` (port 5185) với `ConnectionStrings:ReadinessDatabase`,
`Jwt:SigningKey`, `InternalApi:ApiKey`; migrate tự động lúc startup. Docker: `readiness.api` port 6105.
Mẫu request: `Readiness.Api.http`.

## Endpoint

| Endpoint | operationId | Quyền | Function |
|---|---|---|---|
| `POST /api/v1/work-areas/{id}/readiness-checks` | `createReadinessCheck` | LEADER của khu vực | F-RDY-02 |
| `PUT /api/v1/readiness-checks/{id}/items` | `replaceReadinessItems` | LEADER (chỉ khi PLANNING; body là mảng → version qua `If-Match`) | F-RDY-02 |
| `GET /api/v1/readiness-checks/{id}` | `getReadinessCheck` | PARISH, LEADER, MO cùng parish | F-RDY-02 |
| `PUT /api/v1/readiness-checks/{id}/items/{itemId}` | `recordReadinessResult` | LEADER | F-RDY-03 |
| `POST /api/v1/readiness-checks/{id}/items/{itemId}/evidence` | `attachReadinessEvidence` | LEADER, VOLUNTEER được giao corrective task của item | F-RDY-03 |
| `PUT /api/v1/readiness-checks/{id}/items/{itemId}/corrective-task` | `linkCorrectiveTask` | LEADER | F-RDY-04 |
| `POST /api/v1/readiness-checks/{id}/items/{itemId}/recheck` | `recheckReadinessItem` | LEADER | F-RDY-05 |
| `POST /api/v1/readiness-checks/{id}/confirm` | `confirmAreaReadiness` | LEADER | F-RDY-05 |
| `POST /api/v1/readiness-checks/{id}/reopen` | `reopenReadinessCheck` | PARISH cùng parish, LEADER của khu vực | F-RDY-05 |
| `GET /api/v1/seasons/{id}/readiness` | `getSeasonReadiness` | PARISH, LEADER, MO cùng parish | F-RDY-06 |
| `PUT /internal/work-area-scopes/{id}`, `/internal/season-scopes/{id}`, `/internal/task-scopes/{id}` | — | `X-Internal-Api-Key` | feed projection tạm |

Ngoài parish → 404; season ARCHIVED → 409 `SEASON_READ_ONLY`.

## Quy tắc (BA 8.12 + 9.8, D-04, BR-52, BR-53, BR-66)

- Mỗi khu vực một checklist (unique `work_area_id` → 409 `READINESS_CHECK_EXISTS`, kể cả khi tạo song song).
  Item do leader tự định nghĩa (không template), tên không trùng, 1–100 item, `mandatory` mặc định true.
- Checklist: PLANNING → IN_REVIEW / NEEDS_CORRECTION → READY → REOPENED. Có kết quả đầu tiên là rời PLANNING;
  NEEDS_CORRECTION khi còn item bắt buộc FAILED / CORRECTIVE_ACTION / RECHECK.
- Item: PENDING → PASSED / FAILED → CORRECTIVE_ACTION → RECHECK → PASSED / FAILED. Kết quả đầu tiên chỉ cho item PENDING
  (sau reopen: cả item PASSED). Item bắt buộc FAILED phải có corrective task trước khi recheck (BR-66); item không bắt
  buộc FAILED được recheck trực tiếp.
- `linkCorrectiveTask`: task phải là CORRECTIVE, cùng khu vực, chưa CANCELLED (theo `task_projection`); task đã
  COMPLETED → item sang RECHECK ngay. Khi Task báo corrective task COMPLETED (`task-scopes` feed) → item sang RECHECK
  trong cùng transaction với projection.
- `confirmAreaReadiness`: work area phải ở `READINESS_REVIEW` (mọi task không CANCELLED đã COMPLETED — BA 9.2, BR-73), nếu
  không 409 `WORK_AREA_NOT_IN_READINESS_REVIEW`; mọi item bắt buộc PASSED, nếu không 409 `READINESS_MANDATORY_NOT_PASSED` (BR-52).
  Từ 07/12/2026: khu đang `NEEDS_CORRECTION` do vừa reopen vẫn được xác nhận **khi `task_projection` không còn task mở**
  (leader nộp lại checklist mà không lập corrective task) — trước đây kẹt vĩnh viễn ở 409. Task `DISMANTLE` đang chạy
  không tính là task mở (thu dọn cuối mùa không phải điều kiện hoàn thành khu — F-TSK-24).
  `reopenReadinessCheck`: chỉ READY, lý do bắt buộc (BR-53).
- Version của checklist bảo vệ mọi thay đổi item (DbContext đánh dấu checklist modified khi item đổi → `xmin` tăng);
  response item trả `checkVersion` để gửi `If-Match` lần sau.
- Event (đang log, chờ outbox F-PLT-05): `readiness.item.failed`, `readiness.area.ready`, `readiness.area.reopened`.

## File bằng chứng (F-NTF-01)

`evidenceFileIds` / `attachReadinessEvidence` chỉ nhận file đã upload xong (`UPLOADED`/`ATTACHED`), purpose
`READINESS_EVIDENCE`, do chính người gọi upload — kiểm tra qua NotificationAudit `GET /internal/files/{id}`
(`NotificationAuditClient:BaseAddress`). Sai → 422 `FILE_NOT_FOUND` / `FILE_NOT_UPLOADED` / `FILE_PURPOSE_MISMATCH` /
`FILE_NOT_OWNED`; NotificationAudit không trả lời → 503 `FILE_SERVICE_UNAVAILABLE`. Không cấu hình địa chỉ → bỏ qua kiểm tra.

## Event từ TaskExecution

`TaskIntegrationEvent` qua RabbitMQ (`TaskEvents:Enabled`) hoặc `POST /internal/task-events`: `task.status.changed`,
`task.assignment.responded` (ACCEPTED) cập nhật `task_projection` của task đã project (BuildingBlocks README §5.6).
Feed scope của Parish (`/internal/season-scopes`, `/internal/work-area-scopes`) nhận đúng body Parish đang gửi (không cần
`seasonStatus`, có projection `season_scope`).

## Outbox (event ra ngoài)

Event (bảng "Event" ở trên) ghi vào `integration_event_outbox`, `OutboxDispatcher` đẩy lên RabbitMQ dưới dạng
`ReadinessIntegrationEvent` (BuildingBlocks README §5.7). Broker chết → event nằm chờ, tự gửi lại khi broker sống.

## Việc còn mở

- Cột kỹ thuật ngoài ERD v3.6.2: `readiness_item.item_position` (thứ tự hiển thị), `readiness_item.evidence_file_ids`
  (đến khi NotificationAudit giữ liên kết file — F-NTF-01).
- Tạo corrective task từ Readiness cần `POST /internal/tasks` của TaskExecution; hiện trả 409
  `CORRECTIVE_TASK_CREATE_UNAVAILABLE` khi không gửi `taskId`.
- Trạng thái work area lấy từ projection (`/internal/work-area-scopes`); Parish (F-PAR-09) phải đẩy `READINESS_REVIEW`
  kịp thời, nếu không Leader bị chặn confirm.
- Projection nạp qua `/internal/*-scopes` đến khi có consumer `planning.*`, `task.status.changed`.
