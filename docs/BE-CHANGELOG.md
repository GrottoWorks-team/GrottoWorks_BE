# BE Changelog

## 2026-12-08 (rev 73) — Chỉ đổi giáo khu phụ trách khi mùa chưa kích hoạt

- Branch: `feat/backend-workflow-improvements`
- Service: ParishCoordination (kèm FE web)
- Files: `ParishCoordination.Application/WorkAreas/Commands/AssignWorkAreaCommunity/AssignWorkAreaCommunityCommandHandler.cs`,
  `ParishCoordination.Api/Endpoints/WorkAreaEndpoints.cs`, `tests/ParishCoordination.UnitTests/AssignWorkAreaCommunityHandlerTests.cs`

### Change

- `PUT /api/v1/work-areas/{id}/community` trước đây chỉ chặn mùa `COMPLETED`/`ARCHIVED` nên vẫn đổi được cộng đoàn khi mùa
  đang chạy — trong khi phân công khu vực đã được đẩy sang Resource/Readiness/TaskExecution và báo cáo của giáo xứ đã
  chốt theo cộng đoàn cũ. Nay **chỉ mùa `PLANNING` (chưa kích hoạt)** mới đổi được; các trạng thái khác trả
  `409 SEASON_INVALID_STATE` với thông điệp nói rõ lý do.
- FE: sửa lỗi form khu vực không hiện ô chọn cộng đoàn khi sửa (BE không trả `level`, form suy ra từ `communityId`), cho
  phép bỏ cộng đoàn (gửi `communityId: null`), và khoá + giải thích khi mùa đã kích hoạt.
- Test mới: `Activated_season_is_read_only`.
## 2026-12-08 (rev 72) — Trần báo cáo vật tư theo phần còn tại hiện trường (thu dọn không trả hai lần)

- Branch: `feat/backend-workflow-improvements`
- Service: Resource (kèm FE web)
- Files:
  - `Resource.Application/Inventory/MaterialReportHandlers.cs`
  - `Resource.Infrastructure/Inventory/TaskMaterialReportStore.cs`
  - `Resource.Domain/Inventory/TaskMaterialReport.cs` (thông điệp validate)
  - `tests/Resource.UnitTests/Fakes.cs`, `Inventory/MaterialReportTests.cs`

### 1. Fix — vật tư thu hồi ở báo cáo thu dọn vẫn không vào kho khu

- **Nguyên nhân**: nghiệm thu báo cáo thu dọn bỏ qua **cả dòng** khi dòng cấp phát đó đã được **báo cáo khác nghiệm thu**
  (`ListVerifiedAllocationItemIdsAsync`). Thực tế nhiệm vụ xây dựng thường được nghiệm thu trước (trả phần dư), nên mọi
  dòng của báo cáo thu dọn đều bị bỏ qua → không sinh `TASK_RETURN` → kho khu không tăng.
- **Fix**: thay danh sách "dòng đã nghiệm thu" bằng **tổng số đã tiêu thụ** (`SumVerifiedConsumedAllocationItemsAsync`
  / `SumVerifiedConsumedSelfPurchaseItemsAsync` = Σ còn dư + hỏng + mất của các báo cáo khác đã nghiệm thu). Nghiệm thu
  luôn cộng `TASK_RETURN` cho phần dư của chính báo cáo đang xét; chống cộng trùng bằng **trần báo cáo** thay vì bỏ dòng.

### 2. Fix — không dùng "số đã cấp" làm trần cho việc thu dọn

- `TaskReportSourceLine` có thêm `Reportable` = số đã cấp/mua **trừ** phần báo cáo khác đã nghiệm thu, tức **phần còn
  thực sự ở hiện trường**. Việc xây dựng trả dư trước rồi mới tháo dỡ là luồng bình thường, nên trần của việc thu dọn
  phải là phần **đã dùng thật**, không phải số đã cấp.
- Áp dụng cho: form báo cáo (`listTaskAllocationLines` → `reportableQuantity`), validate khi nộp, validate khi nghiệm
  thu, và `taskMaterialReportItemDto.reportableQuantity` (dòng nào hết vật tư trên công trình thì không còn trong form).
- `usedQuantity` của báo cáo nghiệm thu tính trên `reportableQuantity`, nên báo cáo thu dọn không còn "đã dùng" âm.

### 3. Fix — thiếu validate dư + hỏng + mất

- Trước đây form của trưởng nhóm chỉ kiểm tra `remaining ≥ 0`; BE chặn theo **số đã cấp** nên dư + hỏng + mất vượt phần
  còn tại hiện trường vẫn nộp được và MO vẫn nghiệm thu được → kho khu bị cộng vượt.
- Nay cả hai phía chặn theo `reportableQuantity`: FE báo lỗi ngay trên dòng và tắt nút gửi/nghiệm thu; BE trả
  `MATERIAL_REPORT_QUANTITY_INVALID` / `MATERIAL_REPORT_VERIFIED_QUANTITY_INVALID` với thông điệp "at most the {n} still
  on site for this task".
- Nghiệm thu báo cáo đến sau (ví dụ báo cáo xây dựng nghiệm thu sau khi báo cáo thu dọn đã trả hết) cũng bị chặn thay
  vì bỏ qua im lặng — MO buộc đối chiếu lại số liệu.

### 4. Test

- `Dismantle_report_reconciles_only_what_the_construction_task_left_on_site` — form chỉ còn 20 m dây / 9 bóng (đã trừ
  phần dư xây dựng trả), dòng mua đã dùng hết bị loại; nghiệm thu cộng **+2** bút toán `TASK_RETURN`.
- `Dismantle_report_cannot_exceed_the_material_left_on_site` — báo 30 m khi chỉ còn 20 m → `MATERIAL_REPORT_QUANTITY_INVALID`.
- `Verified_values_of_a_later_report_cannot_return_more_than_is_left_on_site` — nghiệm thu đến sau bị chặn
  (`MATERIAL_REPORT_VERIFIED_QUANTITY_INVALID`).
- Bỏ `Verifying_a_dismantle_report_never_returns_the_same_material_twice` (luật cũ "bỏ dòng" không còn).
## 2026-12-08 (rev 71) — Thu hồi vật tư sau thu dọn vào kho, tách nhu cầu thực khỏi ước lượng, chi hoàn cho TNV

- Branch: `feat/backend-workflow-improvements`
- Service: Resource, TaskExecution, ApiGateway (kèm FE web)
- Files:
  - `Resource.Infrastructure/Inventory/InventoryStore.cs` (`GetRequiredTotalsAsync`)
  - `Resource.Application/Inventory/IInventoryStore.cs`, `Resource.Domain/Inventory/InventoryCalculator.cs` (docs)
  - `Resource.Application/Inventory/MaterialReportHandlers.cs`, `Resource.Infrastructure/Inventory/TaskMaterialReportStore.cs`
  - `Resource.Application/Inventory/SelfPurchaseHandlers.cs`, `Resource.Api/Requests/EmergencyPurchaseRequests.cs`,
    `Resource.Api/Endpoints/SelfPurchaseEndpoints.cs`
  - `TaskExecution.Application/Scopes/TaskScopeAccess.cs`, `TaskExecution.Application/Assignments/AssignmentService.cs`,
    `TaskExecution.Api/Endpoints/AssignmentEndpoints.cs`
  - `ApiGateway/YarpApiGateway/appsettings.json`
  - `tests/Resource.UnitTests/Fakes.cs`, `Inventory/MaterialReportTests.cs`, `Inventory/SelfPurchaseTests.cs`
  - `tests/TaskExecution.UnitTests/Application/AssignmentTestFixture.cs`, `DirectAssignmentTests.cs`,
    `Api/TaskGatewayRouteTests.cs`

### 1. Fix — vật tư trả về sau thu dọn không vào kho

- **Nguyên nhân**: khi nghiệm thu báo cáo thu dọn, mọi dòng cấp phát từng xuất hiện trong **bất kỳ** báo cáo khác đều bị
  bỏ qua (`ListReportedAllocationItemIdsAsync`), kể cả báo cáo còn `SUBMITTED`/`REVISION_REQUIRED`. Vật tư thu hồi vì
  thế không sinh `TASK_RETURN` và không bao giờ cộng vào kho khu.
- **Fix**: thêm `ListVerifiedAllocationItemIdsAsync` / `ListVerifiedSelfPurchaseItemIdsAsync` — chỉ bỏ qua dòng mà báo
  cáo khác đã **NGHIỆM THU** (số phận vật tư đã chốt, tránh cộng tồn hai lần). Báo cáo chưa nghiệm thu không chặn nữa,
  nên nghiệm thu báo cáo thu dọn cộng đúng phần dư (`TASK_RETURN`) vào kho khu. Vẫn giữ luồng: muốn về kho tổng thì MO
  lập phiếu trả vật tư + PARISH xác nhận.
- Test mới: `Dismantle_report_returns_materials_whose_earlier_report_was_not_verified` (trước đây 0 bút toán, nay +2).

### 2. Change — nhu cầu thực của khu tách khỏi ước lượng ban đầu của giáo xứ

- `GetRequiredTotalsAsync` thôi lấy `max(ước lượng, tổng nhiệm vụ)`. "Cần" của khu bây giờ là **tổng vật tư các nhiệm
  vụ khai** (`task_material_plan`); ước lượng ban đầu chỉ còn là **trần phân bổ ban đầu**
  (`ParishDistributionLimits`, không đổi).
- Khu **chưa có dòng nhu cầu nhiệm vụ nào** (projection rỗng / dữ liệu seed cũ không chạy qua event) vẫn tạm dùng ước
  lượng để không mất nhu cầu; ngay khi khu có ít nhất một nhiệm vụ khai vật tư thì chỉ số nhiệm vụ quyết định. Vì vậy
  vật tư chỉ nằm trong ước lượng mà không nhiệm vụ nào khai sẽ không còn tạo thiếu hụt/nhu cầu mua.
- Không đổi DTO/route: `GET /inventory`, shortages, material-needs, purchase guard dùng chung công thức này.

### 3. Fix — chi hoàn cho TNV mua vật tư

- **Nguyên nhân 1**: gateway thiếu route `POST /api/v1/tasks/{taskId}/reimbursements` → FE web gọi qua gateway luôn 404
  dù Resource đã có endpoint.
- **Nguyên nhân 2**: MO chỉ nhập được phiếu hoàn cho **trưởng nhóm** (`payee = task.created_by_user_id`), không có chỗ
  chỉ định TNV đã bỏ tiền.
- **Fix**: thêm route YARP `resource-task-reimbursements-route` (Order -1) và `payeeUserId` (optional) trên request
  `RecordEmergencyPurchase`. MO chọn người nhận tiền: trưởng nhóm (mặc định) **hoặc** TNV đã được phân công; người khác
  → 422 `TASK_REIMBURSEMENT_PAYEE_INVALID`; thiếu cả hai → `TASK_LEADER_NOT_FOUND` như cũ. TNV tự gửi hoá đơn
  (`/emergency-purchases`) vẫn nhận tiền cho chính mình.
- **Fix (TaskExecution)**: `GET /tasks/{taskId}/assignments` trước đây chỉ LEADER đọc được nên FE của MO không lấy được
  danh sách TNV để chọn người nhận tiền. Nay MO **của khu** cũng đọc được (chỉ đọc; mọi thao tác ghi vẫn LEADER-only).
- FE web: dialog hoàn ứng thêm ô **Người nhận tiền hoàn** (trưởng nhóm + TNV đã nhận việc), mặc định trưởng nhóm.

### 4. Contract

- **Additive**: `POST /tasks/{taskId}/reimbursements` nhận thêm `payeeUserId`; route gateway mới; DTO không đổi.
- Không migration, không đổi schema.

### 5. Tests

- `Resource.UnitTests`: **313/313 pass** (thêm 2 test ở mục 1 và 3).
- `TaskExecution.UnitTests`: **454/454 pass** (thêm test MO đọc assignments + TNV bị chặn).
- FE: `npm run lint` (tsc) sạch; `vitest` nhóm materials + locales 10/10 pass, full suite 340/340.

### 6. Verify

- Khu có báo cáo nhiệm vụ mới `SUBMITTED` → nghiệm thu báo cáo thu dọn → `GET /inventory` thấy `confirmedAvailable`
  tăng đúng phần dư.
- Mùa có nhiệm vụ khai vật tư: `GET /work-areas/{id}/shortages` tính theo nhiệm vụ, không còn bị kéo lên bằng ước lượng;
  khu chưa có nhiệm vụ vẫn hiện theo ước lượng.
- MO gọi `POST /api/v1/tasks/{id}/reimbursements` qua gateway → 201; chọn TNV → `payeeUserId` = TNV, PARISH duyệt chi
  ghi bút toán cho đúng người.

## 2026-12-07 (rev 70) — Kiểm kê kho tổng: lưu nháp rồi lưu thật (bỏ bước duyệt)

- Branch: `feat/backend-workflow-improvements`
- Service: Resource
- Files:
  - `Resource.Domain/Inventory/Stocktake.cs` (`Finalize`, tách `EnsureCountComplete`)
  - `Resource.Application/Inventory/StocktakeHandlers.cs` (`FinalizeStocktakeCommandHandler`, approve dùng poster)
  - `Resource.Application/Inventory/StocktakeLedgerPoster.cs` (mới — ghi sổ điều chỉnh dùng chung)
  - `Resource.Application/DependencyInjection.cs`, `Resource.Api/Endpoints/StocktakeEndpoints.cs`
  - `tests/Resource.UnitTests/Inventory/StocktakeTests.cs`

### 1. Yêu cầu

Kho tổng không cần quy trình "gửi duyệt → người thứ hai duyệt" nữa. Ban hành giáo **lưu nháp** trong lúc đếm
(mở lại sửa nhiều lần) rồi bấm **lưu thật** để khoá số và ghi điều chỉnh thừa/thiếu vào sổ kho.

### 2. Thay đổi

- Domain: `Stocktake.Finalize(userId, now)` cho phép `DRAFT → APPROVED` với cùng kiểm tra "đếm đủ dòng + có lý do
  mọi chênh lệch" (`EnsureCountComplete`), không đòi lý do tự duyệt. `Submit`/`Approve`/`Reject` giữ nguyên cho
  phiên cũ đã gửi duyệt.
- Application: phần ghi sổ + phát event (`parish.material.stock.changed`, `stocktake.reviewed`) tách sang
  `StocktakeLedgerPoster` để `Approve` (legacy) và `Finalize` dùng chung; thêm `FinalizeStocktakeCommandHandler`.
- API mới: `POST /api/v1/stocktakes/{id}/finalize` (PARISH), body `{ version }`, `If-Match` như các thao tác khác.
  Trả `StocktakeDto` với `status = APPROVED`, `approvedBy/approvedAt` là người bấm lưu thật.

### 3. Contract

- **Additive**: thêm endpoint finalize; không đổi route cũ, không đổi schema, **không migration**.

### 4. Tests

- `Parish_warehouse_draft_can_be_saved_then_finalized_without_a_second_approver` — PATCH giữ `DRAFT`, finalize →
  `APPROVED`, sổ kho ghi `ADJUSTMENT_LOST -2`, event `parish.material.stock.changed`.
- `Finalizing_with_an_unexplained_variance_is_rejected` — thiếu lý do chênh lệch → 422 `STOCKTAKE_VARIANCE_REASON_REQUIRED`, không ghi sổ.
- `Resource.UnitTests`: **311/311 pass**.

### 5. Verify

- API qua gateway: mở phiên → PATCH `DRAFT` → `POST /finalize` → `APPROVED` (approvedBy = PARISH).
- Web `/community/stocktake`: dialog đếm chỉ còn **Huỷ · Lưu nháp · Lưu thật** (có confirm), danh sách bỏ nút
  Duyệt/Từ chối, nhãn trạng thái `APPROVED` đổi thành "Đã lưu thật".

## 2026-12-07 (rev 69) — Báo cáo vật tư của việc đối chiếu cả dòng MUA TRỰC TIẾP (self-purchase)

- Branch: `feat/backend-workflow-improvements`
- Service: Resource (kèm commit code của Readiness đã ghi ở rev 66)
- Files:
  - `Resource.Application/Inventory/MaterialReportHandlers.cs`, `ISelfPurchaseStore.cs`, `SelfPurchaseHandlers.cs`
  - `Resource.Domain/Inventory/TaskMaterialReport.cs`, `Resource.Domain/Purchases/SelfPurchaseReceipt.cs`
  - `Resource.Infrastructure/Inventory/SelfPurchaseStore.cs`, `TaskMaterialReportStore.cs`, `InternalPurchaseReadStore.cs`
  - `Resource.Infrastructure/Data/Configurations/TaskMaterialReportConfigurations.cs` + migration `20261207063318_TaskPurchaseMaterialReportSources`
  - `Resource.Api/Endpoints/MaterialReportEndpoints.cs`, `SelfPurchaseEndpoints.cs`, `Requests/*.cs`, `Resource.Contracts/Events/MaterialReportEvents.cs`
  - `tests/Resource.UnitTests/**`

### 1. Thay đổi

- `task_material_report_item` có thể trỏ **dòng cấp phát** (`material_allocation_item_id`, nay nullable) **hoặc**
  **dòng mua trực tiếp cho việc** (`self_purchase_item_id`), ràng buộc `one_source` đảm bảo đúng một nguồn.
- Phạm vi báo cáo của một việc = dòng cấp phát + dòng mua trực tiếp (self-purchase/emergency) của việc đó; việc
  DISMANTLE nhận toàn bộ dòng của các task trong khu (như trước). Nghiệm thu cộng tồn kho theo đúng nguồn dòng.
- DTO `TaskMaterialReportItemDto`/`TaskAllocationLineDto`: `materialAllocationItemId` nullable + thêm
  `selfPurchaseItemId` (**additive**). Không đổi route.
- Migration `TaskPurchaseMaterialReportSources` (có migration).

### 2. Kiểm chứng

- `dotnet build GrottoWorks_BE.slnx` sạch; `Resource.UnitTests` **309/309**, `Readiness.UnitTests` **60/60**.
- FE tương ứng (dialog báo cáo vật tư, trang kho, tự mua) `tsc` + 337/337 test pass; Mobile `tsc --noEmit` sạch
  với endpoint `POST /tasks/{id}/emergency-purchases`.

## 2026-12-07 (rev 68) — Đơn chấm công trả kèm nhiệm vụ + sửa endpoint closeout không khởi động được

- Branch: `feat/backend-workflow-improvements`
- Service: TaskExecution
- Files:
  - `TaskExecution.Application/Attendance/AttendanceService.cs` (`AttendanceRequestDto` + `AttendanceRequestEntry`)
  - `TaskExecution.Application/Attendance/IAttendanceStore.cs`
  - `TaskExecution.Application/Attendance/AttendanceRequestReview.cs`
  - `TaskExecution.Infrastructure/Attendance/AttendanceRequestQueries.cs`
  - `TaskExecution.Api/Endpoints/InternalCloseoutEndpoints.cs`
  - `tests/TaskExecution.UnitTests/Application/AttendanceTestStore.cs`, `tests/TaskExecution.UnitTests/Application/AttendanceReviewTests.cs`

### 1. Bug

1. **Cột "Nhiệm vụ" trên màn Giờ đóng góp (leader) luôn trống (—).**
   `GET /work-areas/{id}/attendance-requests` trả `AttendanceRequestDto` **không có** `taskId`/`taskName`, dù store đã
   join `task_assignment → task` để lọc theo khu. FE đọc `row.taskName` nên luôn undefined.
2. **`GET /internal/seasons/{seasonId}/closeout` làm API không khởi động được.**
   Handler nhận `TaskExecutionDbContext db` **thiếu `[FromServices]`** → Minimal API suy luận DbContext là body và
   ném `InvalidOperationException: Body was inferred but the method does not allow inferred body parameters` khi dựng
   endpoint (phát hiện qua `BrokerScopeRouteTests`, 1 test đỏ). Container đang chạy là image build trước file này.

### 2. Fix

- Store trả `AttendanceRequestEntry(Request, TaskId, TaskName)` cho cả `RequestsPageAsync` (leader) và
  `MyRequestsPageAsync` (mobile), join `task_assignment → task`. Sắp xếp trên anonymous type rồi map record sau khi
  materialize (EF không dịch được `OrderBy` trên record dựng bằng constructor).
- `AttendanceRequestDto` thêm `TaskId`/`TaskName` (additive, default null) — `From(row, taskId, taskName)`.
- `InternalCloseoutEndpoints`: `[FromServices] TaskExecutionDbContext db`.

### 3. Contract

- **Additive**: `attendance-requests` (leader + my-requests) thêm `taskId`, `taskName`. Không đổi route/schema,
  không migration.

### 4. Tests

- `Leader_request_list_includes_the_task_of_each_request` — đơn PENDING của leader trả đúng `TaskId`/`TaskName`.
- `TaskExecution.UnitTests`: **451/451 pass** (trước đó 1 test routes đỏ vì bug `[FromServices]`).

### 5. Verify

- `GET /work-areas/e8229d00…/attendance-requests?status=PENDING` → `taskName="Thi công lớp Nền móng"`.
- Web leader (ngan.nguyen, mùa 2026) màn Giờ đóng góp hiển thị nhiệm vụ trong dòng đơn check-in.

## 2026-12-07 (rev 67) — File content mất object trả 404 thay vì 503

- Branch: `feat/backend-workflow-improvements`
- Service: NotificationAudit
- Files:
  - `NotificationAudit.Application/Files/FileUpload.cs` (thêm `FileObjectMissingException`, map 404 ở `CompleteUploadHandler`)
  - `NotificationAudit.Application/Files/FileContent.cs` (map 404 cho `GET /files/{id}/content`)
  - `NotificationAudit.Infrastructure/Files/S3FileObjectStorage.cs` (nhận diện `NoSuchKey`/404)
  - `tests/NotificationAudit.UnitTests/FileContentTests.cs`, `tests/NotificationAudit.UnitTests/FileFinalizationTests.cs`

### 1. Bug

`GET /api/v1/files/{id}/content` trả **503 `FILE_STORAGE_UNAVAILABLE`** cho cả trường hợp *object key không còn
trong bucket* (S3 `NoSuchKey`/404). `OpenReadAsync`/`InspectAsync`/`CopyToPrivateAsync` bắt `catch (Exception)`
chung rồi ném `FileStorageUnavailableException`, handler map thẳng sang 503. Hệ quả thực tế: seed `--reset`
giữ metadata asset (`file_object` + `design_asset`) nhưng bucket bị dời/xoá → toàn bộ 36 model 3D và ảnh bản đồ
giáo xứ trả 503, FE tưởng storage sập và retry vô ích.

### 2. Fix

- Thêm `FileObjectMissingException` (Application layer) tách khỏi `FileStorageUnavailableException`.
- `S3FileObjectStorage`: bắt `AmazonS3Exception` với `ErrorCode = NoSuchKey` hoặc `StatusCode = 404`
  (**trừ** `NoSuchBucket`) → `FileObjectMissingException`; `NoSuchBucket`/`AccessDenied`/timeout vẫn 503.
- Handler map missing object → `FILE_NOT_FOUND` **404**:
  - `GetFileContentHandler` (content stream, lỗi user gặp),
  - `CompleteUploadHandler` (object pending biến mất khi finalize).

### 3. Contract

- **Additive/behavioral**: cùng route, lỗi dữ liệu chuyển 503 → 404 `FILE_NOT_FOUND`; không đổi schema,
  không migration. FE/app đang coi 503 là "thử lại" sẽ retry đúng hơn khi gặp 404.

### 4. Tests

- `A_file_whose_object_vanished_returns_not_found_not_storage_unavailable` — storage fake ném
  `FileObjectMissingException` → `DomainException` code `FILE_NOT_FOUND`, status 404.
- `NotificationAudit.UnitTests`: 175/175 pass.

### 5. Việc cần làm thêm

- Dữ liệu demo: 37 `file_object` (1 `MapImage` + 36 `DesignAsset`) trỏ key không còn trong R2 đã được xoá,
  `design_asset` nạp lại qua `seed-parish-map.mjs --force` + `seed-test-model.mjs` + `seed-asset-catalog.mjs`;
  bucket R2 hiện khớp 100% với DB (0 missing). Nên bổ sung cảnh báo trong `seed.mjs --reset` khi giữ asset mà
  bucket đã đổi.

## 2026-12-07 (rev 66) — Sửa kẹt xác nhận sẵn sàng sau khi reopen

- Branch: `feat/backend-workflow-improvements`
- Service: Readiness
- Files:
  - `Readiness.Application/Checklists/ChecklistHandlers.cs`
  - `Readiness.Application/Scope/TaskProjectionHandlers.cs`
  - `Readiness.Infrastructure/Scope/TaskProjectionStore.cs`
  - `tests/Readiness.UnitTests/ChecklistHandlerTests.cs`, `tests/Readiness.UnitTests/Fakes.cs`
  - `Services/Readiness/README.md`

### 1. Bug

`POST /api/v1/readiness-checks/{id}/confirm` trả `409 WORK_AREA_NOT_IN_READINESS_REVIEW` vĩnh viễn khi:

1. Khu đã READY và Parish **reopen** checklist (BR-53) → khu sang `NEEDS_CORRECTION` (`readiness.area.reopened`).
2. Leader **nộp lại** checklist (`/submit`) mà không lập corrective task → checklist `IN_REVIEW`, mọi item `PASSED`,
   nhưng ParishCoordination giữ `Reopened = true` nên khu không bao giờ về `READINESS_REVIEW`.
3. Guard cũ chỉ so `work_area_status` của projection → confirm luôn 409, không có đường thoát (deadlock).

### 2. Fix

`confirmAreaReadiness` xét đúng điều kiện BR-73 thay vì chỉ nhãn trạng thái:

- Cho phép khi khu ở `READINESS_REVIEW`, **hoặc**
- Khu ở `NEEDS_CORRECTION` **và** `task_projection` không còn task nào chưa COMPLETED/CANCELLED.

Corrective task còn mở (hoặc task WORK/PURCHASE chưa xong) vẫn 409 như cũ. Task `DISMANTLE` đang `IN_PROGRESS`
**không** chặn: tháo dỡ cuối mùa không phải điều kiện hoàn thành khu (BR-73, F-TSK-24) — ParishCoordination cũng
bỏ qua `DISMANTLE` khi reconcile. Thêm `ITaskProjectionStore.ListByWorkAreaAsync` để đọc task của khu.

### 3. Tests

- `Reopened_area_can_be_confirmed_once_every_task_is_completed` — khu `NEEDS_CORRECTION`, mọi task COMPLETED/CANCELLED
  → confirm thành công, phát `readiness.area.ready`.
- `Reopened_area_can_be_confirmed_while_cleanup_is_still_running` — DISMANTLE `IN_PROGRESS` không chặn confirm.
- `Reopened_area_stays_blocked_while_corrective_work_is_open` — còn corrective `IN_PROGRESS` → vẫn 409.
- `Readiness.UnitTests`: 60/60 pass; build solution sạch.

### 4. Kiểm chứng trên stack local

`reopen` (khu → `NEEDS_CORRECTION`, có task "thu dọn" `IN_PROGRESS`) → `POST /confirm` trả **200**,
`readiness.area.ready` phát đi, `work_area` + `work_area_scope` về `READY`.

## 2026-12-07 (rev 65) — Chốt mùa yêu cầu đã CÔNG BỐ quyết toán chi thu

- Branch: `feat/backend-workflow-improvements`
- Service: Reporting (endpoint nội bộ mới) + ParishCoordination (gate)
- Files:
  - `Reporting.Api/Endpoints/InternalFinanceStatementEndpoints.cs` (new) + `ReportingEndpoints.cs`
  - `ParishCoordination.Application/Seasons/Commands/CompleteSeason/ISeasonCloseoutClient.cs`
  - `ParishCoordination.Infrastructure/Closeout/ReportingClientOptions.cs` (new)
  - `ParishCoordination.Infrastructure/Closeout/SeasonCloseoutClient.cs`
  - `ParishCoordination.Infrastructure/DependencyInjection.cs`
  - `ParishCoordination.Application/Seasons/Commands/CompleteSeason/CompleteSeasonCommandHandler.cs`
  - `ParishCoordination.Api/appsettings.json`, `docker-compose.override.yml`
  - `tests/ParishCoordination.UnitTests/CompleteSeasonHandlerTests.cs`

### 1. Change — thêm điều kiện thứ 7 vào gate chốt mùa

`POST /api/v1/seasons/{id}/complete` giờ **cũng** yêu cầu quyết toán chi thu của mùa đã được công bố:

| Điều kiện | Nguồn |
|---|---|
| Quyết toán chi thu đã CÔNG BỐ (statement `Published`) | Reporting `finance-statement-status` |

- Thiếu → blocker `"Chưa công bố quyết toán chi thu của mùa"` trong `409 SEASON_CLOSEOUT_INCOMPLETE`.
- Lý do nghiệp vụ: chỉ khi công bố thì TNV và mọi thành viên mới đọc được số tiền; chốt mùa trước khi
  công bố sẽ khoá mùa mà giáo xứ chưa minh bạch quyết toán.

### 2. Endpoint nội bộ mới (Reporting)

- `GET /internal/seasons/{seasonId}/finance-statement-status` → `{ data: { published: bool, status: "PUBLISHED"|"DRAFT"|null } }`.
- Bảo vệ bằng `X-Internal-Api-Key` (`InternalApiKeyFilter`), không có route ở gateway, ẩn khỏi OpenAPI.

### 3. Config mới

- `ReportingClient:BaseAddress` cho ParishCoordination (mặc định `http://localhost:6106/`; compose:
  `http://reporting.api:8080/`). Dùng chung `InternalApi:ApiKey`.
- Reporting **phải** có `InternalApi__ApiKey` (đã có sẵn trong compose) — thiếu key thì gate trả
  `503 SEASON_CLOSEOUT_UNAVAILABLE` (fail-closed, không cho chốt mùa khi không kiểm tra được).

### 4. Test

- `ParishCoordination.UnitTests`: 377/377 pass, thêm test `Unpublished_finance_statement_blocks_completion`.
- `Reporting.UnitTests`: 100/100 pass.
- Smoke test thật: mùa READY + statement `DRAFT` → `409` với 2 blocker
  (`"Vật tư còn ở 2 khu chưa trả về kho tổng; Chưa công bố quyết toán chi thu của mùa"`); đã khôi phục data demo.

## 2026-12-07 (rev 64) — Chặn chốt mùa khi chưa thu dọn xong (season closeout gate)

- Branch: `feat/backend-workflow-improvements`
- Service: ParishCoordination (gate), Resource + TaskExecution (internal closeout endpoints)
- Files:
  - `Resource.Api/Endpoints/InternalCloseoutEndpoints.cs` (new)
  - `TaskExecution.Api/Endpoints/InternalCloseoutEndpoints.cs` (new)
  - `ParishCoordination.Application/Seasons/Commands/CompleteSeason/ISeasonCloseoutClient.cs` (new)
  - `ParishCoordination.Application/Seasons/Commands/CompleteSeason/CompleteSeasonCommandHandler.cs`
  - `ParishCoordination.Application/Seasons/Commands/CompleteSeason/CompleteSeasonResult.cs`
  - `ParishCoordination.Infrastructure/Closeout/` (new: `ResourceClientOptions`, `SeasonCloseoutClient`)
  - `ParishCoordination.Infrastructure/DependencyInjection.cs`
  - `ParishCoordination.Api/Endpoints/SeasonEndpoints.cs`
  - `ParishCoordination.Api/appsettings.json`, `docker-compose.override.yml`
  - `tests/ParishCoordination.UnitTests/CompleteSeasonHandlerTests.cs`

### 1. Change — điều kiện chốt mùa (gate)

`POST /api/v1/seasons/{id}/complete` chỉ thành công khi **tất cả** điều kiện sau thoả:

| Điều kiện | Nguồn |
|---|---|
| Không còn nhiệm vụ chưa hoàn thành (mọi khu) | TaskExecution `openTasks` |
| Không còn yêu cầu hỗ trợ mở (chưa Completed/Closed/Cancelled/Fulfilled) | TaskExecution `openSupportRequests` |
| Không còn đồ mượn chưa trả | Resource `borrowedItemsOpen` |
| Không còn phiếu hoàn tiền tự mua chờ duyệt | Resource `selfPurchasesPending` |
| Đã kiểm kê **kho tổng** cuối mùa và ở trạng thái duyệt | Resource `parishStocktakeApproved` |
| Không còn vật tư tồn ở khu (chưa trả về kho tổng) | Resource `areasWithRemainingStock` |

- Mỗi điều kiện không đạt sinh một dòng `blockers` tiếng Việt (kèm số lượng) trả về cho FE.
- Mã lỗi: `409 SEASON_CLOSEOUT_INCOMPLETE` (có `blockers`), `503 SEASON_CLOSEOUT_UNAVAILABLE` khi không gọi được
  service nguồn (fail-closed: không cho chốt mùa khi không kiểm tra được).
- Contract: `CompleteSeasonResponse` thêm field `blockers: string[]` (**additive**), `outcome` thêm 2 giá trị mới.
  Endpoint mới là internal (`/internal/seasons/{seasonId}/closeout`) — không expose qua gateway.

### 2. Config mới

- `ResourceClient:BaseAddress` (mặc định `http://localhost:6103/`; compose: `http://resource.api:8080/`).
- Dùng chung `InternalApi:ApiKey` (`X-Internal-Api-Key`) — thiếu/sai key thì 2 endpoint internal trả 401.

### 3. Test

- `ParishCoordination.UnitTests`: 376/376 pass, gồm 2 test mới cho gate (blockers + unavailable).

## 2026-12-07 (rev 63) — Báo cáo: "Mua hàng" theo phiếu chi thật, Sẵn sàng dễ đọc, TNV đọc được quyết toán đã công bố

- Branch: `feat/backend-workflow-improvements`
- Service: Reporting
- Files:
  - `Reporting.Application/Reports/ReportHandlers.cs`
  - `Reporting.Application/Finance/FinanceStatementHandlers.cs`
  - `tests/Reporting.UnitTests/ReportTests.cs`

### 1. Change — báo cáo `PURCHASES` thôi hiện "purchase request"/"dự toán"

- Rows giờ lấy từ **sổ quỹ** (`fund_transaction` kind `EXPENSE`, category `PURCHASE`) của mùa: mỗi dòng là một
  **phiếu chi mua vật tư thật** — phiếu nhập kho tổng của ban phụ trách (`parish_purchase_receipt`) hoặc phiếu
  **hoàn tiền vật tư tự mua đã duyệt** (`self_purchase_receipt`).
- Cột: Ngày · Nội dung · Nhà cung cấp/người nhận · Số phiếu · Người chi · Số tiền. Totals: `receipts`, `paidAmount`.
- Bỏ hoàn toàn `purchaseRequestId`, `estimatedTotal`, `actualCost`, `deliveries` khỏi báo cáo (không còn khái niệm dự toán).
- Contract: `ReportDataDto` giữ nguyên shape; chỉ đổi `columns/rows/totals` của **report type PURCHASES** (additive-ish,
  FE cũ sẽ hiện cột trống nếu chưa cập nhật).

### 2. Change — báo cáo `READINESS` dễ đọc, không còn note kỹ thuật/BR-xx

- Mỗi khu có 1 dòng `Tổng quan` (kết quả: `Đạt` / `Cần sửa` / `Chưa đánh giá`) + các dòng lịch sử với nhãn tiếng Việt
  (`Lần đánh giá`, `Mục không đạt`, `Mở lại khu`, `Duyệt sẵn sàng`, `Gửi duyệt`), cột bắt buộc `Bắt buộc/Không bắt buộc`.
- Notes mô tả cách đọc; đã bỏ mã BR-21/25/39 khỏi notes các báo cáo Vật tư/Chấm công/Quyên góp.

### 3. Change — TNV đọc được bản quyết toán ĐÃ CÔNG BỐ

- `FinanceStatementAccess.Readers` thêm `VOLUNTEER`; `GET /seasons/{id}/finance-statement` với role VOLUNTEER chỉ trả về
  khi statement đã `Published` (chưa công bố → `403 FINANCE_STATEMENT_NOT_PUBLISHED`). Endpoint `GET .../finance-statement/public`
  vẫn là đường đọc cho mọi thành viên.
- Bản công bố giữ các dòng tiền: tiền được cấp, **tiền quyên góp đã thực nhận**, **vật tư tự mua có hoá đơn**,
  **ban phụ trách mua trực tiếp cho kho tổng**, sổ quỹ thu/chi/số dư.

### 4. Data (SeedingData, ngoài git)

- `parish_purchase_item` được seed (trước đây biên lai có `total_cost` nhưng **0 dòng vật tư**) và **nhân bản theo mùa**
  (`CLONE_TABLES` thêm `parish_purchase_item`).
- Bỏ kiểm kê kho khu vực; chỉ còn **kiểm kê kho tổng cuối mùa** ở trạng thái `APPROVED`.
- `backfill-readmodels.mjs` ghi thêm bút toán `EXPENSE/PURCHASE` cho từng biên lai nhập kho tổng và từng phiếu hoàn tiền
  đã duyệt → báo cáo Mua hàng/sổ quỹ có số liệu thật.

> Chưa làm trong đợt này (cần endpoint tổng hợp liên service + rebuild 3 service): điều kiện **hoàn thành mùa** kiểm tra
> việc xong/kho trả về/kiểm kê kho tổng/đồ mượn đã trả/YCC hỗ trợ đóng/hoàn tiền đã chi. Đề xuất: mỗi service thêm
> `GET /internal/seasons/{id}/closeout` và ParishCoordination gọi 2 endpoint đó trong `CompleteSeasonCommandHandler`.


## 2026-12-06 (rev 62) — Báo cáo vật tư thu dọn phủ vật tư cấp cho nhiệm vụ của công trình + sửa tồn kho bị cộng đôi khi trả vật tư dư

- Branch: `feat/backend-workflow-improvements`
- Service: Resource
- Files:
  - `Resource.Domain/Inventory/InventoryCalculator.cs`
  - `Resource.Application/Inventory/MaterialReportHandlers.cs`
  - `Resource.Application/Inventory/AllocationHandlers.cs` (interface `IAllocationStore`)
  - `Resource.Infrastructure/Inventory/AllocationStore.cs`, `Resource.Infrastructure/Inventory/TaskMaterialReportStore.cs`
  - `Resource.Domain/Inventory/TaskMaterialReport.cs` (thông điệp lỗi)
  - `tests/Resource.UnitTests/Inventory/MaterialReportTests.cs`, `Inventory/InventoryCalculatorTests.cs`, `Fakes.cs`

### 1. Fix — tồn kho bị cộng đôi khi nghiệm thu báo cáo vật tư dư / không giảm khi vật tư đã dùng

- **Bug**: `material_allocation` (MO cấp vật tư cho nhiệm vụ) **không hề ghi ra sổ kho**, còn `TASK_RETURN` lại ghi **dương**
  vào `material_transaction`. Vì `confirmedAvailable = SUM(ledger)` nên:
  - nghiệm thu báo cáo dư → tồn kho **tăng thêm lần nữa** (phần đã cấp chưa từng bị trừ);
  - vật tư **đã dùng** (báo cáo thiếu so với số cấp, vd dây điện đã cắt dùng) → tồn kho **không giảm**.
  Thực tế seed khu `58fd94b7…`, `VAT-007`: nhận 40, cấp 20, báo cáo trả 20 → sổ 60 (tồn thật 40).
- **Fix** (`InventoryCalculator.Calculate`):
  - `confirmedAvailable = unallocated = max(0, ledgerTotal − activeAllocated)` — tồn thực trong kho của khu
    (BR-51: khoản đã cấp không release, hàng trả về đã nằm trong sổ).
    *Ví dụ đúng*: nhận 40, cấp 20, báo cáo còn dư 8 (dùng 12) → sổ 48, tồn **28** (= 40 − 12) ✔
  - `receivedForRequirement = max(0, ledgerTotal − taskReturned)` — vật tư **thực nhận** cho nhu cầu của mùa
    (hàng trả về không tính là nhận thêm lần nữa) ⇒ **Shortage không đổi** so với trước.
  - `Unallocated` giữ nguyên giá trị (`ledgerTotal − activeAllocated`) ⇒ `StockGuard`/cấp phát/trả kho/kiểm kê hành xử y như cũ.
- **Ảnh hưởng**: `confirmedAvailable` trong `GET /inventory`, shortages, stock blockers, dashboard "tồn kho" giờ là tồn thực
  (giảm khi cấp cho nhiệm vụ và khi vật tư bị dùng). `unallocated`/`shortage` **không đổi**.
- Contract: không đổi DTO/route (chỉ đổi giá trị). Migration: không.

### 2. Change — phạm vi báo cáo vật tư của việc THU DỌN

- Báo cáo vật tư của việc `DISMANTLE` (do **trưởng nhóm nhiệm vụ** nộp) giờ gồm **mọi dòng MO đã cấp cho các NHIỆM VỤ của
  công trình đó** (`IAllocationStore.ListItemsOfWorkAreaTasksAsync` — `WorkAreaId = khu` **và** `TaskId IS NOT NULL`),
  **kể cả** dòng đã được báo cáo ở nhiệm vụ khác (khi tháo dỡ phải đối chiếu đủ).
- **Không** gồm phiếu cấp cho khu (phiếu không gắn nhiệm vụ): phần đó MO lập **phiếu trả kho tổng** (`POST /parish-returns`).
- **Chống nhập kho hai lần**: ở bước nghiệm thu (`VerifyMaterialReportCommandHandler`), dòng nào đã nằm trong một báo cáo
  khác (`ListReportedAllocationItemIdsAsync`) thì **không** sinh bút toán `TASK_RETURN` nữa — nên trưởng nhóm vẫn thấy đủ
  danh sách để khai, mà tồn kho của khu không bị cộng trùng.
- Việc thường (WORK/CORRECTIVE/PURCHASE) giữ nguyên: nộp sau khi vật tư đã được trả qua báo cáo khác thì trả
  `422 MATERIAL_REPORT_ALREADY_REPORTED`.
- `GET /tasks/{taskId}/material-allocations` trả đúng phạm vi này (form FE web + app mobile), nên FE web đã chuyển form báo cáo
  sang endpoint này thay vì `GET /material-allocations?taskId=` (endpoint cũ chỉ LEADER/MO/PARISH đọc được).
  Bộ lọc luôn bỏ qua báo cáo của chính việc đó, nên báo cáo bị MO trả lại vẫn thấy đủ dòng để nộp lại.
- Tests: `Dismantle_task_files_its_report_while_in_review`, `Dismantle_report_lists_every_task_allocation_of_the_work_area`,
  `Verifying_a_dismantle_report_never_returns_the_same_material_twice`, `Dismantle_task_with_nothing_allocated_files_an_empty_report`,
  `Report_form_still_lists_the_lines_of_a_task_whose_report_was_sent_back`.
- Contract: **additive** (`GET /tasks/{id}/material-allocations` trả nhiều dòng hơn với việc thu dọn). Migration: không.
- Verify: Resource **306** test pass, Reporting **100**, TaskExecution **450**; solution build 0 warning/0 error.
- Cần làm thêm: rebuild image `resource.api`.

## 2026-12-06 (rev 61) — Fix 403 khi trưởng khu duyệt đơn đăng ký của TNV (yêu cầu hỗ trợ nhân lực đang mở)

- Branch: `feat/backend-workflow-improvements`
- Service: TaskExecution
- Files: `TaskExecution.Domain/Support/SupportResponse.cs`,
  `TaskExecution.Application/Support/SupportDirectAssignmentLink.cs`,
  `tests/TaskExecution.UnitTests/Application/SupportFulfillmentTests.cs`
- Bug: `POST /api/v1/task-applications/{id}/approve` trả
  `403 SUPPORT_RESPONSE_ACCESS_DENIED — "Individual volunteers may only offer themselves."`
  cho **LEADER**, nếu nhiệm vụ đó có **yêu cầu hỗ trợ nhân lực đang mở** (PUBLISHED/PARTIALLY_FULFILLED).
  Nguyên nhân: sau khi duyệt, `ReviewApplicationAsync` gọi `SupportDirectAssignmentLink.LinkAsync` để ghi phân
  công vào vị trí đang mở của yêu cầu — nhưng `SupportResponse.Create` áp luật "TNV chỉ được tự ứng cử"
  cho **mọi** response không có `communityId`, nên actor = trưởng khu + volunteer = TNV ⇒ chặn.
- Change:
  - Thêm cờ `directAssignment` (tuỳ chọn, mặc định `false`) xuyên suốt `SupportRequest.OfferResponse` →
    `SupportResponse.Create`. Khi `true`: bỏ qua luật tự ứng cử và `VolunteerId = null` (SubmittedBy = người
    phân công, tức trưởng khu).
  - `SupportDirectAssignmentLink` gọi `OfferResponse(..., directAssignment: true)`.
  - Luật cũ **giữ nguyên** cho đường HTTP `POST /support-requests/{id}/responses` (TNV/MO): TNV vẫn chỉ được
    tự ứng cử, cá nhân đứng tên người khác vẫn 403.
- Contract: **không đổi** DTO/route; chỉ đổi hành vi (duyệt đơn không còn 403 oan).
- Migration: không.
- Tests: TaskExecution **450 pass** (thêm `Leader_direct_assignment_records_the_volunteer_on_their_behalf`,
  `Offering_another_person_without_direct_assignment_is_still_forbidden`); solution build 0 warning/0 error.
- Verify end-to-end: đơn `66914f03…` (task `03595337…`, khu Hang đá trung tâm, yêu cầu hỗ trợ PUBLISHED)
  duyệt bằng LEADER `ngan.nguyen@…` → **200 ACCEPTED**; `support_response_member` sinh 1 dòng APPROVED gắn
  `task_assignment_id`, yêu cầu hỗ trợ chuyển **FULFILLED**. Seed đã chạy lại để trả dữ liệu về 4 mùa 2022–2025.
- Cần làm thêm: rebuild image `taskexecution.api` khi deploy (đã build lại trên máy dev 06/12/2026).

## 2026-12-06 (rev 60) — Gỡ hẳn API "ghi nhận lần mua" (yêu cầu bổ sung chỉ là yêu cầu)

- Branch: `feat/backend-workflow-improvements`
- Services: Resource, ApiGateway
- Files: xoá `Resource.Api/Endpoints/PurchaseEndpoints.cs`, `Resource.Api/Endpoints/RecordFileEndpoints.cs`;
  sửa `Resource.Api/Endpoints/ResourceEndpoints.cs` (bỏ `MapPurchaseEndpoints` + `MapRecordFileEndpoints`),
  `ApiGateway/YarpApiGateway/appsettings.json` (bỏ route `resource-purchases-route`), `Services/Resource/README.md`
- Change: đồng bộ toàn bộ hệ thống với chốt "yêu cầu bổ sung không gắn tiền — Ban phụ trách tự mua":
  - **Gỡ 6 route**: `POST /purchase-requests/{id}/purchases`, `POST /purchases/{id}/receipts`,
    `POST /purchases/{id}/confirm-delivery`, `POST /purchases/{id}/request-info`,
    `POST /purchases/{id}/approve-cost-overrun`, `GET /purchases/{id}/receipts/{fileId}/download-url`
    → giờ trả **404** (trước đây tạo được dữ liệu `purchase` mà quyết toán không còn tính ⇒ số liệu sai).
  - Giữ nguyên Domain/Application `Purchase` + handler + event `purchase.delivery.confirmed` + read model
    `rm_purchase_request.actual_cost` để **đọc dữ liệu lịch sử** vẫn chạy; chỉ không còn đường tạo mới.
- Contract: **breaking** — 6 endpoint bị xoá (FE web đã bỏ màn/nút tương ứng cùng ngày); không đổi DTO nào khác
  (`GET /purchase-requests/{id}` vẫn trả `purchases: []`).
- Migration: không.
- Tests: solution build 0 warning/0 error; Reporting 100, Resource/TaskExecution… chạy lại ở lượt sau (chỉ gỡ route).
- Cần làm thêm: rebuild image `resource.api` + `yarpapigateway` (đã build lại trên máy dev 06/12/2026).

## 2026-12-06 (rev 59) — Yêu cầu bổ sung không gắn tiền: bỏ dòng chi theo lần mua khỏi quyết toán

- Branch: `feat/backend-workflow-improvements`
- Service: Reporting
- Files: `Application/Finance/FinanceStatementHandlers.cs`, `tests/Reporting.UnitTests/FinanceStatementTests.cs`
- Change: theo chốt nghiệp vụ 06/12/2026 — **"yêu cầu bổ sung vật tư" là yêu cầu, không phát sinh tiền**; tiền chi
  của mùa chỉ đến từ phiếu **Ban phụ trách mua** (`parish_purchase_receipt`) và **vật tư tự mua có hoá đơn**
  (`self_purchase_receipt`, chỉ tính phiếu `APPROVED`).
  - `FinanceFiguresBuilder`: không còn cộng `rm_purchase_request.actual_cost`; `PurchaseCost` giữ trong DTO/DB
    nhưng luôn = 0 (tương thích bản quyết toán đã chốt và export cũ).
  - Bỏ dòng `purchaseRequests` khỏi `FinanceStatementLineDto[]` ⇒ quyết toán còn 7 dòng
    (`allocatedBudget`, `moneyDonations`, `selfPurchases`, `parishPurchases`, `fundIncome`, `fundExpense`,
    `fundBalance`); `NetAmount = MoneyIn − SelfPurchase − ParishPurchase`.
- Contract: **breaking nhẹ** — client đọc `lines` sẽ không thấy key `purchaseRequests` nữa; field `purchaseCost`
  vẫn tồn tại (luôn 0) nên không vỡ type. Bản quyết toán **đã công bố** vẫn đọc theo `linesJson` đã lưu.
- Migration: không.
- Tests: Reporting **100** (cập nhật: `PurchaseCost = 0`, `Lines = 7`, `NetAmount` 5,6tr / 6tr mẫu).
- Phụ thuộc dữ liệu: seed demo bỏ `purchase`/`purchase_item` (file `23-purchase*.json` đã xoá, bỏ khỏi
  `CLONE_TABLES`) để dữ liệu mẫu khớp luồng; ERP thật không ghi nhận lần mua nữa thì `purchase` để trống.
- Cần làm thêm: rebuild image `reporting.api` (đã build lại trên máy dev ngày 06/12/2026). Nếu muốn bỏ luôn nút
  "Ghi nhận lần mua" trên FE thì cần một đợt FE riêng (endpoint `POST /api/v1/purchase-requests/{id}/purchases`
  vẫn còn).

## 2026-12-06 (rev 58) — Nhãn dòng chi mua trong quyết toán dùng đúng thuật ngữ "yêu cầu bổ sung"

- Branch: `feat/backend-workflow-improvements`
- Service: Reporting
- Files: `Application/Finance/FinanceStatementHandlers.cs`
- Change: chỉ đổi **nhãn dòng** của `FinanceFiguresBuilder` cho khớp thuật ngữ nghiệp vụ hiện tại (không đổi số
  liệu, không đổi công thức):
  - `purchaseRequests`: "Chi theo đơn mua đã duyệt" → **"Chi mua theo yêu cầu bổ sung"** (đây là tiền thật của
    các lần mua đã ghi nhận cho yêu cầu bổ sung đã duyệt; entity `purchase_request` đã được gọi là "yêu cầu bổ
    sung vật tư" từ 02/12/2026, TNV không còn "đi mua").
  - `parishPurchases`: "Ban phụ trách mua cho kho tổng" → **"Ban phụ trách mua trực tiếp cho kho tổng"** (nhấn
    mạnh đây là lần mua **không** gắn yêu cầu bổ sung/khu vực).
- Contract: không đổi (chỉ giá trị `note` của line DTO; `key`/`amount` giữ nguyên).
- Migration: không.
- Tests: Reporting 100 — xanh (không test nào assert chuỗi `note`).
- Cần làm thêm: rebuild image `reporting.api` (đã build lại trên máy dev ngày 06/12/2026).

## 2026-12-05 (rev 57) — Khoá mùa COMPLETED cho kho tổng/quyên góp + bút toán sổ quỹ parish purchase

- Branch: `feat/backend-workflow-improvements`
- Services: Resource, Reporting
- Files / thay đổi:
  - **Resource — kho tổng:** `ParishWarehouseAccess.RequireWritableSeasonAsync` trả 409 `SEASON_CLOSED` khi mùa
    COMPLETED (tồn đầu kỳ, điều chỉnh, phiếu mua, phiếu phân bổ, xác nhận nhận hàng). Thêm
    `RequireCloseoutSeasonAsync` (chỉ chặn ARCHIVED) cho `ParishReturnHandlers` (xác nhận/huỷ trả vật tư) và
    `StocktakeHandlers` (mở/duyệt kiểm kê).
  - **Resource — quyên góp/cho mượn:** `PledgeHandlers` (cam kết vật tư/tiền) và
    `BorrowedItemHandlers.OfferItemForLoan` dùng `EnsureSeasonOpen` (chặn mùa COMPLETED).
  - **Resource — event tiền:** `ParishPurchaseRecorded` (`parish.purchase.recorded`) phát khi ghi phiếu parish mua
    vật tư cho kho tổng.
  - **Reporting — sổ quỹ:** `IntegrationEventHandler.RecordParishPurchase` ghi một bút toán
    `EXPENSE`/`PURCHASE` vào `fund_transaction` cho mỗi phiếu (inbox chống trùng; ngày chi kẹp về hôm nay).
  - **TaskExecution:** bỏ chặn Completed ở `TaskScopeAccess` (để duyệt chấm công, nghiệm thu, fulfill/close YC vẫn
    chạy) và chặn riêng ở `CreateTaskCommand`, `UpdateTaskCommand`, `SpecialTaskService`, `SupportRequests`
    (tạo/sửa) và `PublishSupportRequest` qua `TaskScopeAccess.EnsureSeasonOpen` (409 `SEASON_CLOSED`).
- Contract: additive (event mới), thêm mã 409 `SEASON_CLOSED` ở các đường ghi kho tổng/cam kết.
- Migration: không.
- Tests: Resource 305 (+1: phiếu mua mùa COMPLETED → `SEASON_CLOSED`), TaskExecution 448, Reporting 100 (+1:
  `parish.purchase.recorded` → một bút toán Chi/Mua, redelivery không trùng), ParishCoordination 374; FE 308 + tsc.
- Cần làm thêm: rebuild image resource/reporting/task + gateway nếu deploy.

## 2026-12-05 (rev 56) — Trưởng nhóm nộp báo cáo vật tư, thiếu hụt cuối mùa, khoá mùa COMPLETED, tiền được cấp

- Branch: `feat/backend-workflow-improvements`
- Services: Resource, TaskExecution, ParishCoordination, Reporting, ApiGateway
- Files / thay đổi:
  - **Resource — báo cáo vật tư cho trưởng nhóm nhiệm vụ:** thêm
    `GET /api/v1/tasks/{taskId}/material-allocations` (`MaterialReportEndpoints.cs`,
    `ListTaskAllocationLinesQueryHandler` + `MaterialReportContext.AllocationLinesAsync` trong
    `MaterialReportHandlers.cs`, DI ở `DependencyInjection.cs`). Chỉ trả dòng cấp phát của đúng task; cho
    VOLUNTEER là assignee, trưởng khu/trưởng nhóm nhiệm vụ, MO và PARISH. Route YARP mới
    `resource-task-material-allocations-route` (`ApiGateway/YarpApiGateway/appsettings.json`).
  - **Resource — hết thiếu hụt giả khi trả vật tư cuối mùa:** `IInventoryStore.GetParishReturnTotalsAsync` +
    `InventoryStore` (tổng `PARISH_RETURN`), `InventoryCalculator.Calculate(..., parishReturned)` trừ phần đã trả
    khỏi `required`; `InventoryReader` đọc thêm tổng này. Trả 4/10 thì "cần" và "có" cùng còn 6, shortage vẫn 0.
  - **Resource — khoá ghi khi mùa COMPLETED:** `WorkAreaAccess.EnsureSeasonOpen` (409 `SEASON_CLOSED`, archived
    vẫn `SEASON_READ_ONLY`); `ForMaterialOfficerWriteAsync`/`ForLeaderWriteAsync` và nhánh season-only của
    `MaterialOfficerScope` dùng guard mới. Thêm `ForMaterialOfficerCloseoutAsync` (chỉ chặn ARCHIVED) cho luồng
    cuối mùa: trả vật tư (`ParishReturnHandlers`), kiểm kê (`StocktakeHandlers`), nghiệm thu/trả lại báo cáo vật tư
    (`MaterialReportHandlers`), xác nhận nhận hàng phân bổ (`ParishDistributionHandlers`), xác nhận chuyển vật tư
    hỗ trợ (`SupportTransferHandlers`).
  - **Resource — người quyên góp:** `POST/GET /api/v1/donors` mở thêm role PARISH (cùng giáo xứ) ở
    `DonorEndpoints.cs` để ban hành giáo ghi nhận quyên góp trực tiếp khi danh bạ trống.
  - **Resource — chi phí đã xác thực:** `SelfPurchaseStore.TotalCostAsync` chỉ cộng phiếu `APPROVED` (bỏ
    PENDING_APPROVAL/REJECTED khỏi quyết toán).
  - **TaskExecution:** `SeasonScope.IsClosed`; `GetWorkAreaForLeaderWriteAsync` /
    `GetWorkAreaForMaterialOfficerWriteAsync` trả 409 `SEASON_CLOSED` khi mùa COMPLETED (tạo/sửa task, yêu cầu hỗ trợ).
  - **ParishCoordination:** Update/Assign leader/MO/community/SaveScene chặn cả mùa `Completed` (trước chỉ
    `Archived`) → trả 409 `SEASON_INVALID_STATE` thay vì 500 từ DbContext guard.
  - **Reporting — tiền được cấp:** dòng quyết toán `estimatedBudget` → `allocatedBudget` ("Tiền được cấp cho mùa") và
    **cộng vào `MoneyIn`**; `NetAmount = MoneyIn − các khoản chi` (`FinanceStatementHandlers.cs`).
- Contract: additive (`GET /tasks/{id}/material-allocations`), đổi mã lỗi mới `SEASON_CLOSED` (409), đổi key dòng
  quyết toán `allocatedBudget` (FE đã đọc được cả key cũ).
- Migration: không.
- Tests: Resource 304, TaskExecution 448, ParishCoordination 374, Reporting 99 xanh; FE 308 + tsc; mobile tsc.
- Cần làm thêm: **rebuild image resource/task/parish/notification + gateway** (route mới + guard mới);
  mùa đã COMPLETED không còn tạo/sửa được dữ liệu planning (trừ các luồng closeout ở trên).

## 2026-12-04 (rev 55) — Bổ sung 5 route YARP còn thiếu cho luồng vật tư hỗ trợ chéo khu

- Branch: `feat/backend-workflow-improvements`
- Service: ApiGateway (YarpApiGateway)
- Files:
  - `ApiGateway/YarpApiGateway/appsettings.json`: thêm `task-support-request-fulfill-route`,
    `task-support-material-source-approve-route`, `task-support-material-pending-source-route`,
    `task-support-material-reconcile-route` (cluster `task`) và `resource-support-material-transfer-route`
    (cluster `resource`).
  - `tests/TaskExecution.UnitTests/Api/TaskGatewayRouteTests.cs`: 2 test mới (Theory 4 route task + 1 test route Resource).
- Change: các endpoint đã có trong TaskExecution/Resource từ rev 33/50 (`approve-source`, `pending-source`,
  `reconcile`, `fulfill`, `support-transfer`) nhưng **chưa được YARP route** → gọi qua gateway 6102 trả 404, FE
  chết ở bước "leader khu nguồn duyệt" và "MO khu đích lấy phiếu chuyển để nhận hàng". Nay đã route đủ.
- Contract: không đổi (chỉ mở đường dẫn tới endpoint đã tồn tại).
- Migration: không.
- Tests: `TaskGatewayRouteTests` 13/13 xanh (11 cũ + 2 mới).
- Cần làm thêm: **rebuild image gateway** (`up -d --build yarpapigateway` — `docker restart` không nạp lại config);
  khi deploy Railway/nơi khác cũng phải build lại image tương ứng.

## 2026-12-03 (rev 54) — Chặn phân công trực tiếp TNV ngoài cộng đoàn khi không có yêu cầu hỗ trợ

- Branch: `feat/backend-workflow-improvements`
- Service: TaskExecution
- Files:
  - `Application/Assignments/AssignmentService.cs`: `AssignAsync` gọi `EnsureSameCommunityOrSupportAsync` (trừ việc
    PURCHASE) với mã lỗi riêng `TASK_ASSIGNEE_OUTSIDE_AREA`.
  - `Application/Assignments/TaskApplications.cs`: `EnsureSameCommunityOrSupportAsync` nhận thêm tham số `code`
    (mặc định `TASK_APPLICATION_OUTSIDE_AREA`) để dùng chung cho đơn tình nguyện và phân công tay.
  - `tests/TaskExecution.UnitTests/Application/DirectAssignmentTests.cs`: 2 test mới.
- Change: trước đây trưởng khu lách được luật “TNV chỉ làm việc của cộng đoàn mình” bằng nút phân công trực tiếp.
  Nay phân công TNV khác cộng đoàn chỉ thành công khi chính nhiệm vụ đó có vị trí STAFFING đang mở trong yêu cầu
  hỗ trợ nhân lực; ngược lại trả 422 `TASK_ASSIGNEE_OUTSIDE_AREA` (FE đã có chuỗi dịch).
- Contract: additive — thêm mã lỗi mới, không đổi payload thành công.
- Migration: không.
- Việc cần làm thêm: FE hiển thị lỗi này trong dialog phân công (chuỗi đã có sẵn trong `locales/*/errors.json`).

## 2026-12-03 (rev 53) — Phân công trực tiếp cũng ghi vào yêu cầu hỗ trợ nhân lực; DTO vật tư có số đã nhận

- Branch: `feat/backend-workflow-improvements`
- Service: TaskExecution
- Files:
  - `Application/Support/SupportDirectAssignmentLink.cs` (mới): tìm yêu cầu STAFFING đang mở có vị trí gắn đúng `taskId`,
    còn suất trống; tạo response + member (self-offer) rồi duyệt với `assignmentId` của phân công hiện có
    (`requiresConfirmation: false`) ⇒ yêu cầu tự `PARTIALLY_FULFILLED`/`FULFILLED`, không tạo assignment trùng.
  - `Assignments/AssignmentService.cs` (phân công trực tiếp) và `TaskApplications.cs` (duyệt đơn TNV ngoài khu) gọi
    link service sau khi lưu; tham số optional nên test cũ không đổi.
  - `ISupportRequestRepository.GetOpenStaffingRequestsForTaskAsync` (+ EF impl), `SupportMaterialDto` thêm
    `ExternalReceivedQuantity`.
- Change: phân công trực tiếp / duyệt đơn của TNV ngoài khu giờ **được tính vào yêu cầu hỗ trợ nhân lực** thay vì để
  yêu cầu đứng độc lập. Chi tiết yêu cầu trả thêm số vật tư đã nhận từ quyên góp.
- Contract impact: additive (`SupportMaterialDto.externalReceivedQuantity`); không đổi route.
- Migration: **Không** (dùng cột của rev 52).
- Tests: TaskExecution **441/441** xanh.
- Cần làm thêm: nếu TNV bị huỷ phân công (no-show/cancel) thì chưa hạ member tương ứng — cần vòng đồng bộ ngược.

---
## 2026-12-03 (rev 52) — Quyên góp thực nhận tự cộng vào yêu cầu hỗ trợ vật tư

- Branch: `feat/backend-workflow-improvements`
- Service: TaskExecution
- Files:
  - `TaskExecution.Domain/Support/SupportRequest.cs`: `SupportMaterial.ExternalReceivedQuantity` + `AddExternalReceipt`.
  - `SupportRequest.MaterialReview.cs`: `ReceiveExternalMaterial(materialId, quantity, actor, now)`.
  - `SupportResponse.cs`: `materialSatisfied` cộng thêm phần nhận trực tiếp; `PARTIALLY_FULFILLED` cũng tính phần này.
  - `SupportRequestConfiguration.cs` + migration `AddSupportExternalReceivedQuantity` (`support_request_material.external_received_quantity`).
  - `ISupportRequestRepository.GetOpenMaterialRequestsAsync(area, season)` + implementation (tracked, theo thứ tự tạo).
  - `Application/Support/SupportDonationReceiptIngestion.cs` + `Infrastructure/Support/SupportDonationReceiptConsumer.cs`:
    tiêu thụ `contribution.receipt.confirmed` (Resource) → cộng `UsableQuantity` vào nhu cầu vật tư của **các yêu cầu
    đang mở** (MATERIAL/MATERIAL_DONATION) của đúng khu/mùa, phát `support.request.material.received`, chống trùng bằng
    `IScopeEventInbox` (`support-donation-receipt`).
- Change: trước đây quyên góp về qua Resource nhưng yêu cầu hỗ trợ vật tư **không biết** nên đứng mãi ở
  `PUBLISHED`. Nay quà thực nhận tự đẩy yêu cầu sang `PARTIALLY_FULFILLED`/`FULFILLED` (không cần xác nhận tay).
- Contract impact: **không đổi contract công khai** (dùng event sẵn có + thêm event nội bộ `support.request.material.received`).
- Migration: **Có** — `AddSupportExternalReceivedQuantity`.
- Tests: TaskExecution **441/441** xanh (thêm 2 test: cộng dồn quyên góp → fulfilled; vật tư không có trong yêu cầu bị bỏ qua).
- Cần làm thêm: hiển thị “đã nhận từ quyên góp” trong chi tiết yêu cầu (hiện chỉ trạng thái đổi); E2E qua RabbitMQ nên
  chạy khi có yêu cầu MATERIAL_DONATION đang mở.

---
## 2026-12-03 (rev 51) — Phiếu trả vật tư do MO lập; DTO đơn vào ca có `volunteerId`

- Branch: `feat/backend-workflow-improvements`
- Services: Resource, TaskExecution
- Files:
  - `Resource.Api/Endpoints/ParishReturnEndpoints.cs`: `Writers` chỉ còn `MATERIAL_OFFICER` (tạo/huỷ phiếu trả);
    ban hành giáo vẫn `confirm-receipt` (PARISH). Trước đây PARISH cũng tạo được nên UI parish hiện nút “Lập phiếu trả”.
  - `TaskExecution.Application/Attendance/AttendanceService.cs`: `AttendanceRequestDto` thêm `VolunteerId` (additive) —
    màn Giờ đóng góp của trưởng khu hết hiện “Không rõ tình nguyện viên”.
- Change: nghiệp vụ trả vật tư dư: **MO lập phiếu**, **ban hành giáo xác nhận nhận hàng**. Đơn vào ca trả kèm người
  nộp để FE hiển thị tên.
- Contract impact: **breaking nhẹ** với PARISH gọi `POST /parish-returns` hoặc `cancel` (nay 403); DTO additive.
- Migration: **Không**.
- Tests: Resource **303**, TaskExecution **437/439** (2 test route DI fail sẵn, không liên quan).
- Cần làm thêm: FE parish đã ẩn nút lập/huỷ phiếu trả; báo cáo vật tư nay do **trưởng nhóm nhiệm vụ** nộp (FE xác định
  qua `teamLeaderAssignmentId`), BE vẫn cho người tạo việc nộp dự phòng vì `task_projection` chưa có team leader.

---
## 2026-12-03 (rev 50) — Xác nhận tay “đã nhận đủ quà” cho yêu cầu hỗ trợ quyên góp

- Branch: `feat/backend-workflow-improvements`
- Service: TaskExecution
- Files:
  - `TaskExecution.Domain/Support/SupportRequest.Closure.cs`: `FulfillManually(actor, expectedVersion, now)` — chỉ cho
    `MATERIAL_DONATION`/`MIXED` ở `PUBLISHED`/`PARTIALLY_FULFILLED`, set `FULFILLED` (idempotent: đã fulfilled → false).
  - `TaskExecution.Application/Support/FulfillSupportRequest.cs`: handler mới + event `support.request.fulfilled`.
  - `TaskExecution.Api/Endpoints/SupportClosureEndpoints.cs`: `POST /api/v1/support-requests/{id}/fulfill` (LEADER, MO).
  - `DependencyInjection.cs`: đăng ký handler; `tests/.../SupportFulfillmentTests.cs` (+2), route test bổ sung handler.
- Change: yêu cầu hỗ trợ **quyên góp vật tư** không có response nên trước đây kẹt ở `PUBLISHED`/`PARTIALLY_FULFILLED`
  và không thể `CLOSED` (Close đòi `FULFILLED`). Nay trưởng khu/thủ kho xác nhận **đã nhận đủ quà** → `FULFILLED`
  → mới đóng được.
- Contract impact: **additive** (endpoint + event mới).
- Migration: **Không**.
- Tests: TaskExecution **437/439** (2 test route DI fail sẵn, không liên quan).
- Cần làm thêm: FE đã có nút “Đã nhận đủ quà” trong chi tiết yêu cầu; mobile chưa có.

---
## 2026-12-03 (rev 49) — Quyết toán có dòng ngân sách dự kiến của mùa

- Branch: `feat/backend-workflow-improvements`
- Services: ParishCoordination, Reporting
- Files:
  - `ParishCoordination.Contracts/Events/PlanningEvents.cs`: `SeasonScopeSnapshot` + `decimal? EstimatedBudget = null`
    (tham số cuối, optional → không phá caller cũ); `PlanningSnapshotMapper.Season` map `season.EstimatedBudget`.
  - `Reporting.Domain/Scope/SeasonScope.cs`: cột `EstimatedBudget`, `Create/Apply` nhận budget (null thì giữ giá trị cũ —
    task snapshot không mang budget).
  - `Reporting.Application/Scope/ScopeHandlers.cs` + `ScopeReplication.cs`: truyền budget từ snapshot planning.
  - `Reporting.Application/Finance/FinanceStatementHandlers.cs`: thêm dòng đầu `estimatedBudget` (Ngân sách dự kiến của mùa)
    vào `FinanceFiguresBuilder` → được đóng băng cùng `LinesJson` khi công bố.
  - `SeasonScopeConfiguration.cs` + migration `AddSeasonScopeEstimatedBudget` (numeric(14,2) nullable).
  - Tests: `Reporting.UnitTests/FinanceStatementTests.cs` (8 dòng + assert `estimatedBudget = 5.000.000`).
- Change: bản quyết toán thu/chi hiển thị thêm **ngân sách dự kiến** của mùa (lấy từ ParishCoordination qua snapshot).
  Ngân sách đi vào `Lines` nên bản đã công bố vẫn giữ số tại thời điểm chốt.
- Contract impact: **additive** (1 field optional trong snapshot + 1 dòng trong lines).
- Migration: **Có** — `AddSeasonScopeEstimatedBudget`.
- Tests: Reporting **99**, Readiness 57, Resource 303 xanh; TaskExecution 435/437 (2 test route DI fail sẵn).
- Cần làm thêm: bản ghi `season_scope` cũ chỉ có budget khi mùa/khu vực phát sinh snapshot mới; FE đã thêm dòng
  “Ngân sách dự kiến” đầu thẻ quyết toán.

---
## 2026-12-03 (rev 48) — `TaskDto.createdByUserId` để FE chỉ cho leader của việc nộp báo cáo vật tư

- Branch: `feat/backend-workflow-improvements`
- Service: TaskExecution
- Files: `TaskExecution.Application/Tasks/TaskDto.cs` — thêm `CreatedByUserId` (additive) và map từ `task.CreatedByUserId`.
- Change: Resource đã chặn nộp báo cáo vật tư nếu `task.CreatedByUserId != currentUser` (`MATERIAL_REPORT_NOT_ASSIGNEE`),
  nhưng FE không biết ai là leader của việc nên hiện nút cho cả trưởng khu. Nay DTO trả người tạo để FE:
  - chỉ hiện nút **Báo cáo vật tư / Nộp lại** cho đúng leader tạo việc;
  - trưởng khu khác chỉ xem nội dung báo cáo (đã bổ sung bảng chi tiết dòng: đã cấp / còn dư / hỏng / mất).
- Contract impact: **additive** (1 field).
- Migration: **Không**.
- Tests: TaskExecution **435/437** (2 test route DI fail sẵn, không liên quan).

---
## 2026-12-03 (rev 47) — Bỏ bước “phát hành việc”; catalog 3D chuyển cho ban hành giáo

- Branch: `feat/backend-workflow-improvements`
- Services: TaskExecution, ParishCoordination
- Files:
  - `TaskExecution.Domain/Tasks/WorkTask.cs`: `Start`/`BeginWork` cho phép `OPEN` (trước đây chỉ `NOT_STARTED`).
  - `TaskExecution.Application/Tasks/TaskStartService.cs`: bỏ blocker `TASK_NOT_PUBLISHED`; chỉ chặn khi trạng thái
    không phải `OPEN`/`NOT_STARTED`; event start ghi `previousStatus` đúng (`OPEN`/`NOT_STARTED`); việc `DISMANTLE`
    bắt đầu được khi mùa `ACTIVE` **hoặc** `READY` (dọn dẹp diễn ra sau khi mùa sẵn sàng).
  - `ParishCoordination.Api/Endpoints/DesignAssetEndpoints.cs` + `Application/DesignAssets/DesignAssets.cs`:
    create/update/publish/deprecate model 3D cho `PARISH` (ban hành giáo) và `ADMIN`; `IsAdmin` dùng để thấy bản nháp
    cũng gồm `PARISH`.
  - Tests: `TaskExecution.UnitTests/Application/TaskStartTests.cs` thay test “phải mark ready” bằng
    `Open_task_starts_without_a_publish_step_and_a_stale_version_cannot_start_it`.
- Change: việc vừa tạo (`OPEN`) đã hiện cho TNV đăng ký nên **không cần phát hành**; trưởng khu bấm bắt đầu trực tiếp.
  Điều kiện bắt đầu giờ chỉ còn: đúng loại việc, trạng thái `OPEN`/`NOT_STARTED`, mùa `ACTIVE` (cảnh báo thiếu người /
  vật tư / chưa tới giờ vẫn chỉ là advisory, cho bắt đầu sớm).
- Contract impact: **breaking nhẹ** — client cũ gọi `POST /tasks/{id}/ready` vẫn chạy (endpoint giữ nguyên) nhưng không
  còn cần; `TASK_NOT_PUBLISHED` không còn được trả.
- Migration: **Không**.
- Tests: TaskExecution **434/436** (2 test route DI `TaskMaterialRouteTests`/`VolunteerMatchRouteTests` fail sẵn, không
  liên quan), ParishCoordination **374** xanh. E2E: việc `OPEN` bắt đầu trực tiếp → `IN_PROGRESS`; việc `DISMANTLE`
  bắt đầu được khi mùa `READY`.
- Cần làm thêm: FE đã bỏ nút “Phát hành việc” và cho bắt đầu từ `OPEN`; mobile chỉ hiển thị start như cũ.

---
## 2026-12-03 (rev 46) — Việc thu dọn không còn đẩy mùa READY về ACTIVE; mùa có pha CLEANUP

- Branch: `feat/backend-workflow-improvements`
- Service: ParishCoordination
- Files:
  - `ParishCoordination.Domain/Enums/SeasonPhase.cs` (mới): `Execution | Cleanup`.
  - `ParishCoordination.Domain/Entities/Season.cs`: `Phase`, `ReconcileReadiness(..., bool cleanupOpen)`,
    `ReconcileCleanupPhase(...)`; `Complete` reset pha về EXECUTION.
  - `ParishCoordination.Infrastructure/Lifecycle/LifecycleEventProcessor.cs`: task `DISMANTLE` **không** huỷ
    `readiness.Invalidated` nữa; sau khi reconcile khu vực thì tính lại pha mùa từ projection (ưu tiên trạng thái
    trong unit-of-work, tránh đọc bản cũ).
  - `ParishCoordination.Infrastructure/Data/ParishCoordinationDbContext.cs`: `ReconcileReadiness` nhận `cleanupOpen`
    (helper `HasOpenCleanupAsync`).
  - `ParishCoordination.Application/Seasons/SeasonDto.cs`: thêm `Phase` (additive).
  - `SeasonConfiguration.cs` + migration `20261203151734_AddSeasonCleanupPhase`: cột `season_phase` varchar(20),
    default `EXECUTION`. `SystemExportSource` thêm cột.
- Change: trước đây tạo nhiệm vụ thu dọn trên khu vực vừa READY làm `readiness.Invalidated = true` ⇒ khu vực rơi về
  `READINESS_REVIEW`, `Season.ReconcileReadiness` thấy còn khu vực chưa READY nên **mùa READY → ACTIVE** (đúng hiện
  tượng "đang chạy" sau khi tạo việc thu dọn). Nay `DISMANTLE` (F-TSK-24) không phải điều kiện hoàn thành khu vực nên
  không huỷ readiness; mùa giữ `READY` và chỉ chuyển `phase = CLEANUP` khi còn task thu dọn chưa xong.
- Contract impact: **additive** (`SeasonDto.phase`). Enum `SeasonStatus` không đổi.
- Migration: **Có** — `AddSeasonCleanupPhase` (thêm cột, an toàn với dữ liệu cũ nhờ default).
- Tests: ParishCoordination **374** xanh (thêm `Dismantle_task_keeps_the_area_ready_and_switches_the_season_to_cleanup`,
  `Season_reports_cleanup_phase_only_while_an_end_of_season_task_is_open`,
  `Cleanup_phase_never_leaks_into_a_season_that_is_not_ready`); Resource 303, Readiness 57, Reporting 99 xanh.
- E2E qua gateway (mùa 2026): tạo task `DISMANTLE` khi mùa READY ⇒ mùa vẫn **READY**, `phase = CLEANUP`; huỷ task ⇒
  `phase` về **EXECUTION**, khu vực vẫn READY. `GET /seasons` trả `phase`.
- Cần làm thêm: FE hiển thị badge "Đang dọn dẹp" khi `phase = CLEANUP` (đã làm); mùa dev nào từng bị lỗi cần xác nhận
  lại checklist để thoát `NEEDS_CORRECTION`.

---
## 2026-12-03 (rev 45) — Kiểm kê cuối mùa chỉ dành cho kho tổng giáo xứ

- Branch: `feat/backend-workflow-improvements`
- Service: Resource
- Files:
  - `Resource.Api/Endpoints/StocktakeEndpoints.cs`: `Writers` chỉ còn `PARISH` (bỏ `MATERIAL_OFFICER`).
  - `Resource.Application/Inventory/StocktakeHandlers.cs`:
    - `OpenStocktakeCommandHandler`: mở kiểm kê với `workAreaId != null` → 422 `STOCKTAKE_LOCATION_UNSUPPORTED`.
    - `StocktakeContext.LoadForWriteAsync`: phiếu kiểm kê khu vực cũ (legacy) cũng bị chặn sửa/duyệt cùng mã lỗi.
  - Tests: `Resource.UnitTests/Inventory/StocktakeTests.cs` thay 2 test kiểm kê khu vực bằng
    `Work_area_counts_are_not_supported_because_only_the_parish_warehouse_is_counted` và
    `Material_officer_cannot_open_a_stocktake`.
- Change: trước đây MO mở được phiên kiểm kê cho khu vực mình phụ trách và ghi điều chỉnh thừa/thiếu vào sổ khu vực.
  Nay kiểm kê cuối mùa **chỉ** ở kho tổng giáo xứ; vật tư dư ở MO/khu vực đi theo **phiếu trả vật tư**
  (`POST /material-returns`). Giữ nguyên luồng duyệt: PARISH duyệt, người duyệt phải khác người đếm.
- Contract impact: **breaking** với client còn gửi `workAreaId` khi mở kiểm kê, và MO gọi endpoint ghi kiểm kê (nay 403).
  Endpoint/schema không đổi.
- Migration: **Không**.
- Tests: Resource **303** — xanh. FE: bỏ route/nav `/material-officer/stocktake`, dialog mở kiểm kê cố định kho tổng
  (`tsc -b` sạch, vitest 305/305 xanh).
- Cần làm thêm: dọn các phiếu kiểm kê khu vực còn sót trong DB dev nếu có (nay không sửa/duyệt được).

---
## 2026-12-03 (rev 44) — Trả báo cáo vật tư thì hạ cờ nghiệm thu; DTO báo cáo có `taskType`

- Branch: `feat/backend-workflow-improvements`
- Services: Resource, TaskExecution
- Files:
  - `Resource.Contracts/Events/MaterialReportEvents.cs`: thêm `MaterialReportRevisionRequested`
    (`material-report.revision-requested`, version 1).
  - `Resource.Application/Inventory/MaterialReportHandlers.cs`: `RequestReportRevisionCommandHandler` chạy trong
    `IUnitOfWork` và phát event trên khi MO trả báo cáo; `TaskMaterialReportDto` thêm `TaskType`
    (`WORK|PURCHASE|CORRECTIVE|DISMANTLE`).
  - `TaskExecution.Domain/Tasks/WorkTask.Completion.cs`: `UnmarkMaterialReportReceived()`.
  - `TaskExecution.Infrastructure/Tasks/MaterialReportConsumer.cs`: nghe `material-report.revision-requested` → hạ cờ
    `material_report_received` của task (idempotent, chỉ lưu khi cờ đang true).
  - Tests: `Resource.UnitTests/Inventory/MaterialReportTests.cs` (+1: trả báo cáo phát event đúng task/report/officer),
    `TaskExecution.UnitTests/Domain/TaskCompletionTests.cs` (+1: sau khi hạ cờ, duyệt thu dọn lại bị chặn).
- Change: trước đây báo cáo bị MO trả về (`REVISION_REQUIRED`) vẫn để cờ `material_report_received = true` ⇒ việc
  **thu dọn vẫn duyệt được bằng báo cáo đã bị từ chối** (FE chặn nút nhưng API không). Nay Resource phát event, task
  hạ cờ → buộc nộp báo cáo mới trước khi nghiệm thu. Thêm `taskType` để màn MO phân biệt báo cáo việc thường vs thu dọn.
- Contract impact: **additive** (1 event mới + 1 field mới trong DTO; không đổi endpoint).
- Migration: **Không**.
- Tests: Resource **303**, TaskExecution **436** — xanh.
- Cần làm thêm: badge loại việc ở màn MO (FE đã thêm); cân nhắc gửi thông báo cho trưởng nhóm khi báo cáo bị trả.

---

## 2026-12-03 (rev 43) — Vá vòng lặp DISMANTLE: báo cáo vật tư nộp được trước nghiệm thu

- Branch: `feat/backend-workflow-improvements`
- Service: Resource
- Files:
  - `Resource.Domain/Inventory/TaskMaterialReport.cs`: `Submit/Resubmit/Fill` nhận `allowEmpty` — báo cáo **0 dòng**
    hợp lệ khi việc không được cấp vật tư (trước đây chặn `TASK_HAS_NO_ALLOCATION`).
  - `Resource.Application/Inventory/MaterialReportHandlers.cs`: cho phép nộp báo cáo khi task `DISMANTLE` đang
    `SUBMITTED` (không chỉ `COMPLETED`/`Cancelled`), và bật `allowEmpty` khi không có allocation.
  - `tests/Resource.UnitTests/Inventory/MaterialReportTests.cs`: +2 test (`Dismantle_task_files_its_report_while_in_review`,
    `Dismantle_task_with_nothing_allocated_files_an_empty_report`); `tests/Resource.UnitTests/Fakes.cs` thêm `SeedDismantle`.
- Change: P2-10 chặn nghiệm thu `DISMANTLE` khi chưa có `material-report.submitted`, nhưng BR-44 chỉ cho nộp báo cáo sau
  `COMPLETED` ⇒ **vòng lặp chết** (409 `TASK_MATERIAL_REPORT_REQUIRED` mãi mãi). Nay báo cáo nộp được khi việc thu dọn
  đang chờ nghiệm thu, kể cả báo cáo trống để xác nhận “không có vật tư thu hồi”.
- Contract impact: **additive** (nới điều kiện, không đổi schema/endpoint).
- Migration: **Không**.
- Tests: Resource **302** xanh. E2E qua gateway: task `f411d976…` (DISMANTLE, SUBMITTED, 0 allocation) → nộp báo cáo trống
  (201) → event tới TaskExecution → `POST /tasks/{id}/approve` = **COMPLETED** (trước đó 409).
- Cần làm thêm: FE đã hiện thẻ báo cáo vật tư cho việc thu dọn ở trạng thái `SUBMITTED` và chặn nút Duyệt kèm lý do.

---

## 2026-12-03 (rev 42) — Readiness: trưởng khu tạo/gắn nhiệm vụ khắc phục (BR-66)

- Branch: `feat/backend-workflow-improvements`
- Service: Readiness
- Files:
  - `Readiness.Api/Endpoints/ChecklistEndpoints.cs`: `PUT /api/v1/readiness-checks/{checkId}/items/{itemId}/corrective-task`
    thêm `Leader` vào policy (trước chỉ `Parish`/`Admin`).
  - `Readiness.Application/Checklists/ChecklistHandlers.cs`: `LinkCorrectiveTaskAsync` chọn loader theo vai —
    `Leader` đi `ChecklistLoader.ForLeaderAsync` (đúng trưởng khu, mùa còn ghi được), còn lại giữ `ForParishAsync`.
  - `tests/Readiness.UnitTests/ChecklistHandlerTests.cs`: +2 test — `Leader_of_the_area_can_link_the_corrective_task`
    (leader đúng khu gắn task có sẵn; leader khu khác nhận `WORK_AREA_SCOPE_DENIED`) và
    `Leader_creates_the_corrective_task_through_the_readiness_handler` (tạo qua `create` của endpoint,
    không dùng `POST /work-areas/{id}/tasks` nữa vì TaskExecution chỉ nhận `WORK`/`DISMANTLE`).
- Change: mục checklist `FAILED` do ban hành giáo ghi nhận, nhưng **việc khắc phục thuộc trưởng khu** — leader tạo
  task `CORRECTIVE` của khu mình rồi gắn vào mục (hoặc gắn task khắc phục đang mở sẵn có). Ban hành giáo vẫn giữ
  quyền gắn (tương thích dữ liệu cũ); không đổi request/response.
- Contract impact: **additive** (mở rộng quyền, không đổi schema).
- Migration: **Không**.
- Tests: Readiness **57** xanh; FE **305** xanh (`tsc -b` sạch).
- Cần làm thêm: thông báo `readiness.item.failed` cho trưởng khu (hiện chỉ phát event); nút "Khắc phục" ở UI
  leader đã nối, cần kiểm E2E trên mùa đang mở khi demo.

---

## 2026-12-03 (rev 41) — Template công trình dùng chung (`scene-templates`)

- Branch: `feat/backend-workflow-improvements`
- Service: ParishCoordination
- Files:
  - `ParishCoordination.Domain/Entities/SceneTemplate.cs` (mới): aggregate `SceneTemplate` + enum
    `SceneTemplateStatus` (`Draft`/`Published`/`Deprecated`) + `SceneTemplateRuleException`; tên 1–120 ký tự,
    mô tả ≤ 500, scene JSON + `contentHash` (SHA-256) + `layerCount`/`itemCount` chốt lúc chia sẻ.
  - `ParishCoordination.Application/SceneTemplates/SceneTemplates.cs` (mới): DTO summary/detail,
    `ISceneTemplateRepository`, `SceneTemplateAccess` (LEADER/PARISH/ADMIN mới được chia sẻ; tác giả hoặc ADMIN
    đổi trạng thái), handler List/Get/Create/Publish/Deprecate/Rename.
  - `ParishCoordination.Api/Endpoints/SceneTemplateEndpoints.cs` (mới) + `Program.cs`.
  - `ParishCoordination.Infrastructure/Data/Configurations/SceneTemplateConfiguration.cs` (mới),
    `ParishCoordinationDbContext` (`DbSet<SceneTemplate> SceneTemplates`),
    `Infrastructure/Repositories/SceneTemplateRepository.cs` (mới), DI ở `Application` + `Infrastructure`.
  - `ApiGateway/YarpApiGateway/appsettings.json`: route `parish-scene-templates-route`
    (`/api/v1/scene-templates/{**catch-all}` → cluster `parish`).
  - Tests: `ParishCoordination.UnitTests/SceneTemplateTests.cs` (11 tình huống).
  - Migration: `P2-16_SceneTemplates` (bảng `scene_template` + 3 index, gồm unique `content_hash`).
- Change:
  - **Template công trình = một scene nhiều lớp** (layers + items), khác `design-assets` (từng model lẻ).
    Trưởng khu dựng xong khu vực → `POST /api/v1/scene-templates` để chia sẻ cho toàn hệ thống; khu vực khác
    `GET /api/v1/scene-templates/{id}` rồi áp vào scene của mình.
  - Endpoint: `GET /api/v1/scene-templates?status=&mine=`, `GET /{id}`, `POST` (LEADER/PARISH/ADMIN),
    `PATCH /{id}` (đổi tên/mô tả), `POST /{id}/publish`, `POST /{id}/deprecate`.
  - Server kiểm lại tài liệu scene bằng đúng bộ quy tắc của `PUT design-scene` (422 `SCENE_INVALID`,
    `SCENE_SCHEMA_UNSUPPORTED`, `SCENE_LIMIT_EXCEEDED`) và từ chối chia sẻ trùng nội dung (409
    `SCENE_TEMPLATE_DUPLICATE`), scene rỗng (422 `SCENE_TEMPLATE_EMPTY`), TNV chia sẻ (403
    `SCENE_TEMPLATE_ACCESS_DENIED`).
  - Nội dung template là **bản sao độc lập**: sửa khu vực nguồn không đổi template, và template đã deprecate
    không làm hỏng khu vực đã áp dụng.
- Contract impact: **additive** (endpoint + bảng mới, không đổi API cũ).
- Migration: **Có** — `P2-16_SceneTemplates` (bảng mới, không phá dữ liệu cũ).
- Tests: ParishCoordination **371** xanh, gồm 11 test template (chia sẻ, nháp chỉ tác giả thấy, trùng nội dung,
  scene sai cấu trúc, quyền publish/deprecate). E2E qua gateway: chia sẻ template từ trình dựng → danh sách
  `Template 1` → áp dụng lại → scene 4 lớp / 22 item.
- Cần làm thêm: nút "Ngừng chia sẻ" cho tác giả trong thư viện; đếm lượt dùng template; xem trước thumbnail.

## 2026-12-03 (rev 40) — Quyên góp vật tư phải dựa trên yêu cầu hỗ trợ đã phát hành của MO

- Branch: `feat/backend-workflow-improvements`
- Service: Resource (+ TaskExecution endpoint nội bộ)
- Files:
  - `TaskExecution.Api/Endpoints/InternalSupportRequestEndpoints.cs` (mới): `GET /internal/support-requests/{requestId:guid}`
    (`X-Internal-Api-Key`, `AllowAnonymous` + filter), trả snapshot `{id, seasonId, workAreaId, supportType, status,
    materials[{materialId, requiredQuantity}]}` với enum dạng `UPPER_SNAKE` (`MATERIAL_DONATION`, `PARTIALLY_FULFILLED`).
  - `TaskExecution.Api/Endpoints/TaskExecutionEndpoints.cs`: đăng ký endpoint nội bộ.
  - `Resource.Application/Contributions/SupportAppeal.cs` (mới): `SupportAppealSnapshot`,
    `ISupportAppealLookup`, `SupportAppealLookupUnavailableException`; so khớp type/status không phân biệt hoa-thường
    và bỏ `_` (đọc được cả `MATERIALDONATION`).
  - `Resource.Infrastructure/TaskExecution/SupportAppealLookupClient.cs` (mới) + `Resource.Infrastructure/DependencyInjection.cs`:
    typed `HttpClient` (`TaskExecutionClient:BaseAddress`, `InternalApi:ApiKey`, timeout 10s), forward `X-Correlation-Id`.
  - `Resource.Application/Contributions/PledgeHandlers.cs`, `Resource.Domain/Contributions/Donation.cs`
    (`SupportRequestId`, `PledgeMaterial(... supportRequestId ...)`), `Resource.Application/Contributions/DonationHandlers.cs`
    (`DonationDto.SupportRequestId`), `Resource.Api/Requests/DonationRequests.cs`
    (`MaterialPledgeRequest.SupportRequestId` `[Required]`), `Resource.Api/Endpoints/DonationEndpoints.cs`.
  - `Resource.Infrastructure/Data/Configurations/DonationConfigurations.cs`: cột `support_request_id` + index
    `ix_donation_support_request`; migration `P2-21_DonationSupportRequest`.
  - `docker-compose.override.yml`: `TaskExecutionClient__BaseAddress=http://taskexecution.api:8080/` cho resource.api.
  - Tests: `Resource.UnitTests/Contributions/PledgeTests.cs` (7 tình huống mới), `Fakes.cs`, `DonationReceiptTests.cs`,
    `TaskExecution.UnitTests/Api/BrokerScopeRouteTests.cs`.
- Change:
  - **`POST /api/v1/donations/material-pledges` bắt buộc `supportRequestId`**: TNV chỉ cam kết vật tư khi hưởng ứng một
    yêu cầu hỗ trợ `MATERIAL_DONATION` **đã phát hành** (`PUBLISHED`/`PARTIALLY_FULFILLED`) đúng mùa, đúng khu; vật tư
    cam kết phải nằm trong danh sách yêu cầu và số lượng ≤ số lượng yêu cầu. Không còn tự do "quyên góp vì thiếu".
  - Mã lỗi mới: `PLEDGE_APPEAL_REQUIRED` (400/422), `PLEDGE_APPEAL_NOT_FOUND`, `PLEDGE_APPEAL_TYPE_INVALID`,
    `PLEDGE_APPEAL_NOT_OPEN`, `PLEDGE_APPEAL_SCOPE_MISMATCH`, `PLEDGE_MATERIAL_NOT_IN_APPEAL`,
    `PLEDGE_QUANTITY_EXCEEDS_APPEAL` (422), `PLEDGE_APPEAL_UNAVAILABLE` (503, fail-closed khi không gọi được TaskExecution).
    Luật cũ `PLEDGE_MATERIAL_NOT_REQUIRED` vẫn giữ (vật tư phải có trong `material_requirement` đang ACTIVE).
  - **Quyên góp tiền không đổi** (`POST /donations/monetary-pledges`).
- Contract impact: **breaking** với client gửi pledge vật tư mà thiếu `supportRequestId`; **additive** cho response
  (`DonationDto.supportRequestId`) và endpoint nội bộ mới.
- Migration: **Có** — `P2-21_DonationSupportRequest` (thêm cột nullable + index, không phá dữ liệu cũ).
- Tests: Resource **300** xanh, TaskExecution **435** xanh. E2E qua gateway: thiếu `supportRequestId` → 422
  `VALIDATION_FAILED`; appeal không tồn tại `PLEDGE_APPEAL_NOT_FOUND`; appeal loại `MATERIAL` →
  `PLEDGE_APPEAL_TYPE_INVALID`; appeal chưa phát hành → `PLEDGE_APPEAL_NOT_OPEN`; vật tư ngoài appeal →
  `PLEDGE_MATERIAL_NOT_IN_APPEAL`; vượt số lượng → `PLEDGE_QUANTITY_EXCEEDS_APPEAL`; hợp lệ → 201 kèm
  `supportRequestId`.
- Cần làm thêm: FE web + app TNV phải cho chọn đợt kêu gọi đã phát hành trước khi cam kết; **cho mượn
  (`POST /loan-offers`) chưa áp luật tương tự** (làm ở rev sau).

## 2026-12-03 (rev 39) — File service: mẫu 3D dùng chung + stream nội dung file qua gateway

- Branch: `feat/backend-workflow-improvements`
- Service: NotificationAudit
- Files:
  - `Application/Files/FileUpload.cs`: `FileReadAccess` (luật đọc dùng chung), `IFileObjectStorage.OpenReadAsync`,
    `ObjectReadResult`, `GetFileDownloadHandler` dùng luật chung
  - `Application/Files/FileContent.cs` (mới): `GetFileContentHandler`
  - `Infrastructure/Files/S3FileObjectStorage.cs`: `OpenReadAsync` (GetObject qua client nội bộ)
  - `Api/Endpoints/NotificationAuditEndpoints.cs`: `GET /api/v1/files/{fileId}/content`
  - `Application/DependencyInjection.cs`: đăng ký handler
  - Tests: `tests/NotificationAudit.UnitTests/DesignAssetDownloadTests.cs` (mới), `FileFinalizationTests.cs` (fake storage)
- Change:
  - **Quyền tải mẫu 3D**: `GET /files/{id}/download-url` cho phép **mọi người dùng đã đăng nhập** tải file
    `purpose = DesignAsset` (catalog mẫu dùng chung do ADMIN phát hành). Trước đây chỉ người upload tải được →
    trưởng khu/TNV nhận 404 nên trình dựng web và app TNV chỉ còn khối hộp demo.
  - **`GET /api/v1/files/{fileId}/content`** (mới): stream nội dung file qua gateway, cùng luật đọc với `download-url`
    (chủ sở hữu, ảnh sơ đồ của giáo xứ, mẫu 3D). Lý do: bucket R2/MinIO chỉ trả `Access-Control-Allow-Origin`
    khi bucket được cấu hình CORS → `fetch(.glb)` từ trình duyệt/WebView bị chặn dù presigned URL còn hiệu lực.
    Hỗ trợ `Accept-Ranges` để tua/kéo theo byte.
- Contract impact: **additive** (1 endpoint mới + nới quyền đọc file DesignAsset).
- Migration: **Không**.
- Tests: NotificationAudit **174** xanh (2 test mới: mẫu 3D tải được bởi người dùng khác; file nghiệp vụ vẫn riêng tư).
- Cần làm thêm (hạ tầng): nếu muốn client tải thẳng presigned URL (không qua gateway) thì phải bật CORS cho bucket
  (`AllowedOrigins` = domain FE/mobile, `AllowedMethods: GET`, `AllowedHeaders: *`); nếu dùng MinIO nội bộ thì
  `ObjectStorage__PublicEndpoint` phải là URL mà thiết bị truy cập được (không phải `localhost`).

## 2026-12-03 (rev 38) — Đơn đăng ký của TNV + chặn đọc nhiệm vụ khu khác cộng đoàn

- Branch: `feat/backend-workflow-improvements`
- Service: TaskExecution
- Files:
  - `Application/Assignments/AssignmentService.cs` (`MyApplicationsAsync`),
    `Api/Endpoints/AssignmentEndpoints.cs` (`GET /users/me/applications`)
  - `Application/Tasks/VolunteerTaskAreaGuard.cs` (mới), `Application/DependencyInjection.cs`,
    `Api/Endpoints/TaskEndpoints.cs` (`ListTasksAsync` gọi guard)
  - `Application/Support/SupportRequests.cs` (`ISupportTaskLink.HasOpenStaffingForAreaAsync`),
    `Infrastructure/Support/SupportRequestRepository.cs`
  - Tests: `tests/TaskExecution.UnitTests/Application/VolunteerApplicationTests.cs` (mới),
    `Application/AssignmentTestFixture.cs` (fake `ISupportTaskLink` thêm method)
- Change:
  - **`GET /api/v1/users/me/applications`** (VOLUNTEER/PARISH): trả đơn đăng ký (APPLICATION) của chính người gọi
    (`TaskApplicationDto`), để app TNV đọc trạng thái thật thay cho cache cục bộ của thiết bị (cache cũ khiến tài khoản
    đăng nhập sau trên cùng máy thấy “đang đăng ký” dù chưa bấm).
  - **`GET /work-areas/{id}/tasks`**: với role `VOLUNTEER`, chỉ đọc được khi khu thuộc **cộng đoàn của TNV**, hoặc khu
    đang có yêu cầu hỗ trợ **nhân lực** đã phát hành cho nhiệm vụ (`PUBLISHED`/`PARTIALLY_FULFILLED`); ngược lại 403
    `TASK_AREA_OUTSIDE_COMMUNITY`. LEADER/MO/PARISH/ADMIN không bị ảnh hưởng. Luật này khớp `TASK_APPLICATION_OUTSIDE_AREA`
    ở bước nộp đơn.
  - **`GET /tasks/{id}`**: áp cùng luật với TNV (trước đây mở cho mọi TNV cùng giáo xứ nên mở được chi tiết nhiệm vụ khu
    khác cộng đoàn bằng link/id). Ngoại lệ: TNV đã có phân công/đơn đăng ký trên chính nhiệm vụ đó luôn đọc được (kể cả
    khi yêu cầu hỗ trợ đã đóng).
- Contract impact: **additive** (1 endpoint mới); **breaking theo hành vi** với TNV đọc nhiệm vụ khu khác cộng đoàn
  (trước đây 200, nay 403) — app mobile đã bắt lỗi theo từng khu nên chỉ ẩn các khu không được phép.
- Migration: **Không**.
- Tests: TaskExecution **434** xanh (4 test mới: lọc đơn theo người gọi, chặn khu khác cộng đoàn, mở khi có yêu cầu
  hỗ trợ, không ảnh hưởng vai trò staff).

## 2026-12-02 (rev 37) — Ước lượng + readiness do PARISH sở hữu, clone mùa copy dữ liệu khu, mobile báo tiến độ %

- Branch: `feat/backend-workflow-improvements`
- Service: Resource + Readiness + ParishCoordination
- Files:
  - Resource: `Application/Requirements/RequirementHandlers.cs` (`MaterialEstimatePolicy`),
    `Api/Endpoints/RequirementEndpoints.cs`, `Infrastructure/Messaging/SeasonClonedConsumer.cs`,
    tests `Requirements/RequirementTests.cs`
  - Readiness: `Domain/Checklists/ReadinessChecklist.cs` (`SubmitForReview`),
    `Application/Scope/ScopeHandlers.cs` (`ForParishWriteAsync`, `ForParishPlanningAsync`),
    `Application/Checklists/ChecklistHandlers.cs` (`SubmitChecklistForReviewCommandHandler` + đổi loader),
    `Application/DependencyInjection.cs`, `Api/Endpoints/ChecklistEndpoints.cs`,
    `Infrastructure/Messaging/SeasonClonedConsumer.cs`, tests `ChecklistHandlerTests.cs`
  - ParishCoordination: `Contracts/Events/SeasonCloned.cs`,
    `Application/Seasons/ISeasonRepository.cs`, `Application/Seasons/Commands/CloneSeason/CloneSeasonCommand.cs`,
    `Infrastructure/Data/ParishCoordinationDbContext.cs` (`StageSeasonClonedAsync`),
    `Infrastructure/Repositories/SeasonRepository.cs`, tests `CloneSeasonTests.cs`
- Change:
  - **Ước lượng vật tư = của ban hành giáo** (`MaterialEstimatePolicy`): chỉ `PARISH`/`ADMIN` và chỉ khi mùa `PLANNING`;
    **MO không còn tạo/sửa** (endpoint `create/updateMaterialRequirement` bỏ `MATERIAL_OFFICER`). Lý do: ước lượng nhập
    cùng lần tạo khu, kích hoạt mùa là đóng băng; mùa đang chạy thay đổi qua phân bổ/phiếu yêu cầu.
  - **Readiness do PARISH sở hữu**: `createReadinessCheck` + `replaceReadinessItems` = PARISH & mùa `PLANNING`
    (FE đã tạo phiếu ngay trong form tạo khu — trước đây gọi bằng PARISH nên **luôn 403**);
    `recordReadinessResult`, `recheck`, `corrective-task`, `confirm`, `reopen` = PARISH. LEADER chỉ còn
    `attachReadinessEvidence` và **endpoint mới** `POST /api/v1/readiness-checks/{id}/submit`
    (`submitReadinessForReview`, LEADER): bắt buộc mọi mục bắt buộc đã có ≥1 minh chứng, thiếu → 422
    `READINESS_EVIDENCE_MISSING`; phiếu → `IN_REVIEW` để ban hành giáo nghiệm thu.
  - **Clone mùa copy dữ liệu theo khu**: `cloneSeason` phát event `planning.season.cloned`
    (`SeasonClonedPayload`, mapping source→target) trong cùng transaction; **Resource** copy `material_requirement`
    (chỉ dòng `ACTIVE`), **Readiness** copy phiếu + hạng mục (về `PLANNING`, xoá kết quả/minh chứng). Hai consumer
    dùng inbox chống trùng và bỏ qua nếu khu đích đã có dữ liệu. FE **bỏ** đoạn copy ước lượng phía client.
  - **`material_requirement` thành nguồn sự thật của “nhu cầu vật tư”**: `MaterialRequirementStore.ListByWorkAreaAsync`
    đọc dòng ước lượng `ACTIVE` trước, chỉ khi khu chưa có ước lượng mới suy ra từ `task_material_plan` (fallback cho khu
    cũ). Nhờ vậy tab **Nhu cầu vật tư** và giới hạn **phân ban đầu (F2)** dùng đúng con số ban hành giáo đã nhập.
- Contract impact: **additive** (1 endpoint mới `submitReadinessForReview`, 1 event mới); **breaking theo quyền**
  (MO mất quyền ghi ước lượng; LEADER mất quyền tạo/nghiệm thu/duyệt readiness) — FE đã cập nhật cùng ngày.
- Migration: **Không** (không đổi schema).
- Tests: Resource **294**, Readiness **55** (+1 test luồng leader gửi duyệt, +1 test định nghĩa đóng băng sau kích hoạt),
  ParishCoordination **360** (+1 test clone ghi mapping) — xanh.
- UI cùng ngày: FE `ChecklistPage` đổi vai trò (LEADER: tải minh chứng + **Gửi duyệt sẵn sàng**; ban hành giáo: ghi
  Đạt/Không đạt + **Duyệt khu vực sẵn sàng** + mở lại), `CloneSeasonDialog` bỏ copy client, `AreaFormDialog` chỉ cho
  nhập ước lượng khi mùa `PLANNING`; mobile thêm **Cập nhật tiến độ** (`POST /tasks/{id}/progress`, 5–95 %, ghi chú +
  ảnh tuỳ chọn) bên cạnh nút gửi duyệt hoàn thành.

## 2026-12-02 (rev 36) — Bổ sung 2 endpoint FE đang gọi thiếu: đọc phiếu chuyển + đồng bộ nhận vật tư hỗ trợ

- Branch: `feat/backend-workflow-improvements`
- Service: Resource + TaskExecution
- Files: Resource `Api/Endpoints/InventoryEndpoints.cs`, `Application/Inventory/SupportTransferHandlers.cs`,
  `Application/DependencyInjection.cs`; TaskExecution `Api/Endpoints/SupportResponseEndpoints.cs`,
  `Application/Support/ReconcileSupportMaterialReceipt.cs`, `Application/DependencyInjection.cs`
- Change:
  - **Resource**: thêm `GET /api/v1/support-response-materials/{itemId}/support-transfer`
    (`getSupportTransfer`, PARISH/LEADER/MO) trả `SupportTransferDto` **kèm `version`**; quyền đọc theo
    `WorkAreaAccess.ForReadAsync(targetWorkAreaId)`, thiếu phiếu → 404 `SUPPORT_TRANSFER_NOT_FOUND`.
    Trước đây FE gọi endpoint này nhưng BE không có → màn “Nhận vật tư hỗ trợ chéo khu” không lấy được `version`
    nên **không thể xác nhận nhận hàng**.
  - **TaskExecution**: thêm `POST /api/v1/support-response-materials/{itemId}/reconcile`
    (`reconcileSupportMaterialReceipt`, LEADER/MO) — gọi `SupportTransferSynchronization.ReconcileAsync` để kéo snapshot
    `support_transfer` ngay, trả `{ supportRequestId, status, version, item }`; khu đích không đọc được → 403,
    dữ liệu Resource lệch → 503 `SUPPORT_TRANSFER_SYNC_PENDING` (worker vẫn thử lại 15 giây/lần).
- Contract impact: **additive** (2 endpoint; không đổi DTO cũ).
- Migration: **Không**.
- Tests: TaskExecution **430**, Resource **294** — xanh (route mới đăng ký DI đầy đủ).
- Dọn hiển thị (cùng ngày): FE bổ sung 33 khoá i18n còn thiếu (7 khoá từng hiện **chữ thô** như `common.update`,
  `common.remove`, `features.purchases.*`, `features.tasks.noDescription`) và mobile sửa **53 chuỗi mojibake**
  trong `en.json` (`â€”`, `â€¦`, `â€œ`) — audit lại: FE vi/en 0 key thiếu, mobile 0 key thiếu.

## 2026-12-02 (rev 35) — Phiếu hoàn tiền vật tư cho trưởng nhóm nhiệm vụ: MO nhập, PARISH duyệt chi → sổ quỹ

- Branch: `feat/backend-workflow-improvements`
- Service: Resource + Reporting
- Files: Resource `Domain/Purchases/SelfPurchaseReceipt.cs`, `Application/Inventory/SelfPurchaseHandlers.cs`,
  `Application/Inventory/ISelfPurchaseStore.cs`, `Infrastructure/Inventory/SelfPurchaseStore.cs`,
  `Infrastructure/Data/Configurations/SelfPurchaseConfigurations.cs`, `Application/DependencyInjection.cs`,
  `Api/Endpoints/SelfPurchaseEndpoints.cs`, `Api/Requests/EmergencyPurchaseRequests.cs`,
  `Resource.Contracts/Events/SelfPurchaseApproved.cs`, migration `P2-20_SelfPurchaseApproval`,
  tests `Inventory/SelfPurchaseTests.cs`; Reporting `Application/Ingestion/IntegrationEventHandler.cs`,
  tests `ReimbursementFundTests.cs`
- Change:
  - `self_purchase_receipt` thêm `receipt_status` (`PENDING_APPROVAL` | `APPROVED` | `REJECTED`), `payee_user_id`,
    `approved_by_user_id`, `decided_at`, `decision_note`; DTO trả `status/payeeUserId/approvedBy/decidedAt/decisionNote`.
    Dữ liệu cũ nhận `APPROVED` khi migrate (đã ghi nhận xong, không phát sinh chi trùng).
  - Luồng mới **trưởng nhóm nhiệm vụ tự mua**: `POST /api/v1/tasks/{taskId}/reimbursements` (LEADER hoặc VOLUNTEER là
    người lập việc/được nhận việc) — source `TASK_LEADER_REIMBURSEMENT`, hoá đơn bắt buộc, **tổng < 500.000đ**,
    `payee_user_id` = người gửi để PARISH biết hoàn cho ai. Stock vào sổ khu ngay như luồng tự mua cũ.
  - **PARISH duyệt chi**: `POST /api/v1/self-purchases/{id}/approve|reject` (`DecideSelfPurchaseCommandHandler`).
    Từ chối bắt buộc lý do (`SELF_PURCHASE_REJECT_REASON_REQUIRED`); duyệt lại bởi cùng người là no-op, người khác
    duyệt lại → 409 `SELF_PURCHASE_ALREADY_APPROVED`; sai trạng thái → 422 `SELF_PURCHASE_INVALID_STATE`.
  - Duyệt chi phát `self_purchase.approved` (Resource.Contracts) → **Reporting** ghi đúng **một** bút toán
    `EXPENSE`/`PURCHASE` vào `fund_transaction` (số tiền server tính, `paid_by_user_id` = người đã trả tiền,
    `receipt_reference` = mã phiếu `SP-XXXXXXXXXX`); inbox chống ghi trùng khi redelivery.
- Contract impact: **additive** (2 endpoint mới + 1 endpoint hoàn tiền + 5 field DTO + 1 event mới).
- Migration: **Có 1** — `P2-20_SelfPurchaseApproval` (5 cột nullable/không-null có default + index hàng đợi duyệt).
- Tests: Resource **294** (+3: phiếu chờ duyệt → duyệt phát event đúng số tiền và không phát lại; từ chối đòi lý do và
  không có bút toán; trưởng nhóm gửi hoá đơn còn người lạ bị chặn), Reporting **99** (+3: duyệt → 1 bút toán Chi/Purchase;
  redelivery không ghi trùng; event thiếu payee bị từ chối) — xanh.
- UI (FE cùng ngày): panel **“Phiếu hoàn tiền chờ duyệt chi”** trên trang tài chính của PARISH (duyệt/từ chối kèm ghi chú,
  cảnh báo từ chối phải có lý do) + cột trạng thái chi trong bảng phiếu. Mobile: màn `EmergencyPurchaseScreen` đổi thành
  **“Đã mua giúp — gửi hoá đơn”** và gọi `POST /tasks/{id}/reimbursements`, báo “chờ Ban hành giáo duyệt chi”.

## 2026-12-02 (rev 34) — Yêu cầu vật tư kêu gọi toàn TNV/giáo dân: thông báo toàn giáo xứ

- Branch: `feat/backend-workflow-improvements`
- Service: NotificationAudit
- Files: `Infrastructure/Deadlines/NotificationAudienceResolver.cs`,
  `Application/Events/CompleteWorkflowNotifications.cs`, tests `NotificationAudienceClientTests.cs`,
  `SupportNotificationTests.cs`
- Change:
  - `support.request.published` với `supportType = MATERIAL_DONATION` nay có **audience toàn giáo xứ**: mọi
    **VOLUNTEER ACTIVE** (`internal/volunteers`) + mọi **PARISH ACTIVE** (`internal/parish-users?role=PARISH`) của
    giáo xứ. Trước đây loại này không khớp nhánh nào nên **không ai nhận thông báo**.
  - Nội dung thông báo riêng cho lời kêu gọi: “Materials needed — parish appeal” / “A work area is appealing for
    material donations. Open the request to see the list and pledge what you can.”
  - Directory outage vẫn giữ event ở `REQUIRES_CONTEXT` để replay (không gửi rỗng).
  - TNV/giáo dân xem danh sách: đã có sẵn `GET /api/v1/support-requests?supportType=MATERIAL_DONATION&status=PUBLISHED`
    (list theo parish, mọi vai trò trong giáo xứ đọc được); đóng góp đi qua module quyên góp hiện có
    (`GET /seasons/{id}/contribution-needs`, `POST /donations/material-pledges`, MO nhận bằng
    `POST /donations/{id}/receipts`). Lưu ý: pledge chỉ nhận vật tư **có trong ước lượng/nhu cầu của khu**
    (`material_requirement`) — MO cần đưa vật tư kêu gọi vào ước lượng khu.
- Contract impact: **không đổi** contract (chỉ mở rộng audience + copy).
- Migration: **Không**.
- Tests: NotificationAudit **170** (+2: audience toàn giáo xứ gồm TNV + ban hành giáo; copy riêng cho MATERIAL_DONATION) — xanh.

## 2026-12-02 (rev 33) — Bỏ luồng "leader tạo nhiệm vụ đi mua / TNV đi mua"

- Branch: `feat/backend-workflow-improvements`
- Service: TaskExecution + Resource
- Files: TaskExecution `Api/Endpoints/SpecialTaskEndpoints.cs`, `Application/Tasks/SpecialTaskService.cs`,
  `Infrastructure/Tasks/SpecialTaskStore.cs`, `Infrastructure/Tasks/PurchaseTaskConsumer.cs`, `README.md`,
  tests `SpecialTaskTests.cs`; Resource `Domain/Purchases/Purchase.cs`,
  `Infrastructure/Data/Configurations/PurchaseConfigurations.cs`, `Application/Purchases/PurchaseHandlers.cs`,
  `Resource.Contracts/Events/PurchaseDeliveryConfirmed.cs`, `Resource.Contracts/Purchases/InternalPurchaseContracts.cs`,
  `Infrastructure/Purchases/InternalPurchaseReadStore.cs`, migration `P2-19_PurchaseWithoutTask`,
  tests `PurchaseTests.cs`; Gateway `ApiGateway/YarpApiGateway/appsettings.json`; `Services/Resource/README.md`
- Change:
  - **Bỏ** `POST /api/v1/purchase-requests/{requestId}/purchase-tasks` (+ route YARP), `SpecialTaskService.PurchaseAsync`
    và `ISpecialTaskStore.FindPurchaseAsync`: leader khu không còn tạo nhiệm vụ đi mua, TNV không còn nhận việc đi mua.
    Nhiệm vụ `PURCHASE` cũ (nếu có) vẫn đọc/hiển thị bình thường.
  - `purchase.task_id` → **nullable**; `PurchaseDto.TaskId` và event `purchase.delivery.confirmed.TaskId` → `Guid?`.
    Khi lần mua không gắn nhiệm vụ: **MO ghi nhận chính là người mua** trên chứng từ (bỏ `PURCHASE_TASK_REQUIRED`);
    nếu còn nhiệm vụ cũ thì giữ nguyên luật cũ (`PURCHASE_BUYER_NOT_PARISH`).
  - Consumer `task-purchase-events`: delivery **không có task** thì bỏ qua (trước đây sẽ ném lỗi/retry).
- Contract impact: **breaking nhẹ** — endpoint tạo nhiệm vụ đi mua bị xoá; `TaskId` thành nullable trong DTO + 1 event
  (consumer duy nhất là TaskExecution đã cập nhật, Reporting/NotificationAudit không dùng `TaskId`).
- Migration: **Có 1** — `P2-19_PurchaseWithoutTask` (`purchase.task_id` cho phép NULL).
- Tests: TaskExecution **430** (−2 test của luồng đã bỏ), Resource **291** (+1: ghi nhận lần mua không có nhiệm vụ →
  `TaskId = null`, buyer = MO), Reporting **96** — xanh.
- FE (cùng ngày): bỏ hook `useCreatePurchaseTask`, nút + dialog “Tạo việc đi mua” trong chi tiết yêu cầu mua.
  Mobile: nhãn `PURCHASE` giữ lại để hiển thị dữ liệu cũ; luồng mua khẩn cấp của TNV sẽ được thay bằng phiếu hoàn
  trưởng nhóm nhiệm vụ ở đợt E.

## 2026-12-02 (rev 32) — Phiếu phân xuống phải phân biệt "phân ban đầu" và "phân bổ sung"

- Branch: `feat/backend-workflow-improvements`
- Service: Resource
- Files: `Domain/Inventory/ParishDistribution.cs`, `Application/Inventory/ParishDistributionHandlers.cs`,
  `Application/Inventory/ParishInventoryContracts.cs`, `Application/Purchases/PurchaseHandlers.cs`,
  `Application/DependencyInjection.cs`, `Infrastructure/Inventory/ParishDistributionStore.cs`,
  `Infrastructure/Data/Configurations/ParishInventoryConfigurations.cs`,
  `Infrastructure/SystemExport/SystemExportSource.cs`, `Api/Requests/ParishWarehouseRequests.cs`,
  `Api/Endpoints/ParishWarehouseEndpoints.cs`, migration `P2-18_ParishDistributionRequestLink`,
  tests `Inventory/ParishDistributionTests.cs`, `Fakes.cs`
- Change:
  - `parish_distribution` thêm **`distribution_kind`** (`INITIAL` | `SUPPLEMENT`) và **`purchase_request_id`**
    (nullable, FK `purchase_request`, index `ix_parish_distribution_request`). DTO trả thêm `kind`/`purchaseRequestId`.
  - **Phân ban đầu (`INITIAL`)**: mỗi khu/mùa **chỉ một phiếu** (`PARISH_DISTRIBUTION_INITIAL_ALREADY_ISSUED`);
    mọi dòng phải nằm trong **ước lượng vật tư của khu** — chính là `material_requirement` (Resource, nhập từ màn
    tạo/sửa khu) — vật tư ngoài ước lượng → **422** `PARISH_DISTRIBUTION_WITHOUT_ESTIMATE`; vượt ước lượng →
    **422** `PARISH_DISTRIBUTION_EXCEEDS_ESTIMATE` kèm hướng dẫn lập phiếu bổ sung.
  - **Phân bổ sung (`SUPPLEMENT`)**: bắt buộc `purchaseRequestId` của **cùng khu**, yêu cầu phải ở
    `APPROVED`/`BUYER_ASSIGNED`/`PURCHASED`/`PARTIALLY_RECEIVED` (`PARISH_DISTRIBUTION_REQUEST_NOT_APPROVED`);
    dòng phải thuộc yêu cầu (`PARISH_DISTRIBUTION_REQUEST_ITEM_UNKNOWN`) và **không vượt số còn lại** so với các
    phiếu bổ sung trước đó (`PARISH_DISTRIBUTION_EXCEEDS_REQUEST`).
  - Khi khu **xác nhận nhận hàng** phiếu bổ sung, đơn mua tự chuyển `PARTIALLY_RECEIVED`/`COMPLETED` theo số dùng
    được luỹ kế (`PurchaseRequest.MarkDelivered`) — nhận thiếu thì đơn vẫn mở.
  - Phiếu sinh tự động khi MO xác nhận giao hàng mua (`ParishDistributionOrigin.Purchase`) nay là `SUPPLEMENT` và
    gắn đúng `purchase_request_id`.
- Contract impact: **additive** (2 field DTO + 2 field request + hành vi kiểm tra mới; client cũ không gửi `kind`
  mặc định là `INITIAL`, không gửi `purchaseRequestId` thì phải là phân ban đầu).
- Migration: **Có 1** — `P2-18_ParishDistributionRequestLink`; phiếu cũ nhận `INITIAL` làm mặc định (dữ liệu cũ
  vẫn đọc được, không cần backfill).
- Tests: Resource **290** (+8: ước lượng là trần của phân ban đầu, chỉ 1 phiếu ban đầu, vượt ước lượng/ngoài ước lượng,
  bổ sung cần yêu cầu đã duyệt đúng khu, trần theo số còn lại, nhận hàng đóng đơn từng bước, nhận thiếu giữ đơn mở) — xanh.
- FE (cùng ngày): dialog tạo phiếu thêm chọn **Loại phiếu**; phân ban đầu chỉ hiện vật tư trong ước lượng kèm trần số
  lượng; phân bổ sung bắt buộc chọn yêu cầu đã duyệt (`GET /purchase-requests?workAreaId=…`) và đổ sẵn các dòng; bảng
  phiếu thêm cột loại phiếu + mã yêu cầu. Tab "Nhu cầu vật tư" trong chi tiết khu (bản đồ giáo xứ) vẫn là nơi xem
  ước lượng — không thêm nguồn dữ liệu thứ hai.

## 2026-12-02 (rev 31) — Chuyển vật tư giữa các khu: leader khu nguồn duyệt trước khi xuất kho

- Branch: `feat/backend-workflow-improvements`
- Service: TaskExecution
- Files: `Domain/Support/SupportResponseMaterial.cs`, `Domain/Support/SupportRequest.MaterialReview.cs`,
  `Application/Support/SupportMaterialReview.cs`, `Application/Support/SupportRequests.cs`,
  `Infrastructure/Support/SupportResponseMaterialConfiguration.cs`,
  `Infrastructure/Support/SupportRequestRepository.cs`, `Api/Endpoints/SupportResponseEndpoints.cs`,
  `Application/DependencyInjection.cs`, migration `P2-16_SupportSourceApproval`,
  tests `SupportMaterialReviewTests.cs`, `SupportClosureTests.cs`, `SupportTransferSynchronizationTests.cs`,
  `SupportResponseRouteTests.cs`, `SupportRequestTests.cs`, `SupportPublicationTests.cs`
- Change:
  - `support_response_material` thêm `source_approved_by_user_id`, `source_approved_at`. Offer vật tư có **2 bước duyệt**:
    (1) **leader khu NGUỒN** duyệt cho xuất tồn kho — `POST /api/v1/support-requests/{id}/responses/materials/{materialId}/approve-source`
    (LEADER của khu nguồn, `If-Match` version); (2) khu đích duyệt số lượng như cũ. Thiếu bước (1) → **422**
    `SUPPORT_SOURCE_APPROVAL_REQUIRED`.
  - `GET /api/v1/support-material-offers/pending-source` (LEADER) — hàng đợi offer `PENDING` chưa được duyệt nguồn,
    thuộc các khu user đang làm leader.
  - DTO `SupportResponseMaterialDto` thêm `sourceApprovedBy/sourceApprovedAt`; idempotent khi cùng leader duyệt lại,
    leader khác duyệt lại → **409** `SUPPORT_MATERIAL_SOURCE_APPROVED`.
- Contract impact: **additive** (2 field + 2 endpoint + 1 mã lỗi; hành vi duyệt khu đích giờ đòi duyệt nguồn trước).
- Migration: **Có 1** — `P2-16_SupportSourceApproval` (2 cột nullable, không phá dữ liệu cũ).
- Tests: TaskExecution **432** (+3: duyệt đích khi chưa có duyệt nguồn → 422; fixture/test cũ duyệt nguồn trước;
  route mới đăng ký handler) — xanh.
- FE (cùng ngày): panel “Yêu cầu vật tư từ khu khác” cho MO (đối chiếu tồn/thiếu khu mình, gửi đề nghị chuyển)
  và hàng đợi “Đề nghị chuyển vật tư chờ tôi duyệt” cho leader khu nguồn.

## 2026-12-02 (rev 30) — Tách loại yêu cầu hỗ trợ: nhân lực (LEADER) vs vật tư (MO), bỏ "nhân lực + vật tư"

- Branch: `feat/backend-workflow-improvements`
- Service: TaskExecution
- Files: `Domain/Support/SupportRequest.cs`, `Domain/Support/SupportRequest.Publication.cs`,
  `Domain/Support/SupportResponse.cs`, `Application/Scopes/TaskScopeAccess.cs`,
  `Application/Support/SupportRequests.cs`, `Application/Support/PublishSupportRequest.cs`,
  `Api/Endpoints/SupportRequestEndpoints.cs`, tests `SupportRequestTests.cs`, `SupportPublicationTests.cs`,
  `SupportMaterialOfferTests.cs`, `SupportRequestRouteTests.cs`
- Change:
  - `SupportType` thêm **`MaterialDonation`** (kêu gọi toàn bộ TNV/giáo dân hỗ trợ vật tư). `Material` nay mang nghĩa
    **chuyển vật tư giữa các khu** (offer theo `sourceWorkAreaId`). **`Mixed` ngừng dùng** — tạo/sửa/phát hành trả
    **422** `SUPPORT_TYPE_RETIRED`; dữ liệu cũ vẫn đọc được (cột `support_type` là text, **không cần migration**).
  - Phân quyền theo loại: `Staffing` → **LEADER** của khu (`GetWorkAreaForLeaderWriteAsync`); `Material` /
    `MaterialDonation` → **MO** của khu (`TaskScopeAccess.GetWorkAreaForMaterialOfficerWriteAsync`, mới).
    Endpoint tạo/sửa/phát hành cho phép `LEADER` **và** `MO`; service từ chối sai vai trò bằng `WORK_AREA_ACCESS_DENIED`.
  - Kiểm khi phát hành: `Staffing` đòi ≥1 vị trí + không có dòng vật tư; `Material`/`MaterialDonation` đòi ≥1 dòng vật tư
    + không có vị trí (`SUPPORT_TYPE_MISMATCH`). Vị trí chỉ kiểm task cho `Staffing`.
  - Phản hồi: chỉ `Staffing` nhận thành viên, chỉ `Material` nhận offer vật tư; `MaterialDonation` **không nhận response**
    (hỗ trợ qua pledge của module quyên góp) — `SUPPORT_TYPE_MISMATCH`.
- Contract impact: **additive** (thêm giá trị enum + mã lỗi); `Mixed` không còn tạo mới được.
- Migration: **Không**.
- Tests: TaskExecution **431** (+3: MO tạo YC vật tư / LEADER không tạo được vật tư / MO không tạo được nhân lực;
  `Mixed`→`SUPPORT_TYPE_RETIRED`; phát hành đòi đúng dòng theo loại) — xanh.
- FE (cùng ngày): form YC hỗ trợ chọn loại theo vai trò (LEADER = nhân lực; MO = vật tư từ khu khác / kêu gọi giáo dân),
  thêm route + menu `/material-officer/support`.

## 2026-12-02 (rev 29) — Luật đăng ký nhiệm vụ của TNV: chỉ khu mình, hoặc khu khác có YC hỗ trợ nhân lực

- Branch: `feat/backend-workflow-improvements`
- Service: TaskExecution
- Files: `Application/Assignments/TaskApplications.cs`, `Application/Assignments/AssignmentService.cs`,
  `Application/Support/SupportRequests.cs` (`ISupportTaskLink`),
  `Infrastructure/Support/SupportRequestRepository.cs`, `Infrastructure/DependencyInjection.cs`,
  tests `Application/TaskApplicationTests.cs`, `Application/AssignmentTestFixture.cs`,
  `Application/TaskRecruitmentTests.cs`
- Change:
  - `POST /api/v1/tasks/{taskId}/applications` (TNV): nếu TNV **khác cộng đoàn** với khu thì chỉ được đăng ký khi
    nhiệm vụ nằm trong **YC hỗ trợ nhân lực** đã `PUBLISHED`/`PARTIALLY_FULFILLED` (vị trí có `taskId` trùng) —
    ngược lại **403** `TASK_APPLICATION_OUTSIDE_AREA`. TNV **chưa khai cộng đoàn** giữ hành vi cũ (trong giáo xứ).
  - Chặn đăng ký vào nhiệm vụ `PURCHASE`: **422** `TASK_APPLICATION_TYPE_UNSUPPORTED` (nhiệm vụ đi mua do ban
    vật tư xử lý); leader cũng không duyệt được đơn trên task `PURCHASE`.
  - Thêm `ISupportTaskLink.HasOpenStaffingPositionAsync(taskId)` (query `support_request` + `support_request_position`,
    đăng ký DI trỏ cùng instance `ISupportRequestRepository`).
- Contract impact: **additive** — thêm 2 mã lỗi; không đổi route/DTO. Mobile đã lọc theo cộng đoàn ở client nên
  không cần sửa, comment `real.ts` (BE trả `TASK_APPLICATION_OUTSIDE_AREA`) nay đúng.
- Migration: **Không**.
- Tests: TaskExecution **428** (+5: khác cộng đoàn không có YC → 403, có YC → PENDING, cùng cộng đoàn → PENDING,
  chưa khai cộng đoàn → PENDING, apply task PURCHASE → 422) — xanh.

## 2026-12-02 (rev 28) — Scene 3D: tên hiển thị + khoá riêng từng model (additive, `schemaVersion` vẫn 1)

- Branch: `feat/backend-workflow-improvements`
- Service: ParishCoordination
- Files: `Services/ParishCoordination/ParishCoordination.Application/WorkAreas/Scenes/SceneDocument.cs`,
  `tests/ParishCoordination.UnitTests/DesignSceneTests.cs`
- Change:
  - `SceneItemDto` thêm 2 trường **tuỳ chọn** ở cuối: `Name` (1–120 ký tự khi có) và `Locked` (`bool?`).
    Đây là `record` positional nên JSON cũ thiếu 2 trường vẫn deserialize bình thường (`null`).
  - `SceneDocumentRules.EnsureValid`: `Name` có mà rỗng/toàn khoảng trắng hoặc > 120 ký tự → **422**
    `SCENE_INVALID`; `Locked` không cần kiểm (bool).
  - Không đổi `SupportedSchemaVersion = 1`, không đổi giới hạn layer/item/vector.
- Contract impact: **additive** — thêm field tuỳ chọn trong tài liệu `scene` của
  `GET/PUT /api/v1/work-areas/{id}/design-scene`; client cũ (không gửi field) vẫn chạy đúng.
- Migration: **Không** (scene lưu trong cột `jsonb` `scene_json`).
- Lưu ý vận hành: `Serialize()` không bỏ giá trị null nên tài liệu lưu mới có thêm
  `"name":null,"locked":null`; lần Lưu đầu tiên sau khi cập nhật `contentHash` của scene cũ đổi ⇒ tạo
  **1** `scene_version` dù bố cục không đổi, các lần sau ổn định lại.
- Tests: ParishCoordination **359** (+2: lưu `name`/`locked` và vẫn `schemaVersion = 1`; tên rỗng → 422) — xanh.
- FE (cùng ngày): chọn nhiều model (Ctrl/Shift), khoá/mở khoá từng model, đổi tên model, chuyển model
  đang chọn sang lớp khác, xuất GLB (`GLTFExporter`) + xuất JSON của scene; sửa copy "Lưu trên máy" →
  "Lưu bản thiết kế" (scene đã lưu server từ giai đoạn B).

## 2026-12-02 (rev 27) — `closeAttendanceSession`: trưởng khu đóng phiên chấm công hộ

- Branch: `feat/backend-workflow-improvements`
- Service: TaskExecution (+ ApiGateway route)
- Files: `Application/Attendance/AttendanceClose.cs` (mới),
  `Application/Scopes/TaskScopeAccess.cs` (`GetWorkAreaForLeaderOrParishWriteAsync`),
  `Api/Endpoints/AttendanceCloseEndpoints.cs` (mới), `Api/Endpoints/TaskExecutionEndpoints.cs`,
  `ApiGateway/YarpApiGateway/appsettings.json`, tests `Application/AttendanceCloseTests.cs` (mới),
  `Api/AttendanceRouteTests.cs`
- Change:
  - **`POST /api/v1/attendance/{attendanceId}/close`** (LEADER của khu | PARISH): đóng phiên chấm công đang
    mở khi TNV quên check-out. Body `{ version, reason }` + `If-Match` (dùng `TaskVersionPrecondition`,
    thiếu/khác → **412** `ATTENDANCE_VERSION_MISMATCH`); `reason` 5–500 ký tự (ngắn hơn → **422**
    `ATTENDANCE_CLOSE_REASON_REQUIRED`); phiên đã đóng → **409** `ATTENDANCE_NOT_OPEN`;
    không có phiên → **404** `ATTENDANCE_NOT_FOUND`.
  - Trả `AttendanceDto` (id, assignmentId, checkInAt, checkOutAt, approvedMinutes, status, version) + `ETag`.
  - Quyền: thêm `TaskScopeAccess.GetWorkAreaForLeaderOrParishWriteAsync` — trưởng khu phụ trách khu **hoặc**
    PARISH/ADMIN cùng giáo xứ, vẫn chặn mùa `ARCHIVED` (`SEASON_READ_ONLY`).
  - Chạy trong advisory lock theo TNV (`ForVolunteerAsync`) ⇒ không đua với TNV tự check-out.
  - **Audit/lý do**: bảng `attendance` không có cột lý do nên lý do + người đóng đi kèm event
    `attendance.hours.approved` (`closedByUserId`, `closedOnBehalf`, `reason`) → NotificationAudit ghi
    activity log, Reporting cộng giờ (`rm_attendance`).
  - Gateway: thêm route `task-attendance-close-route` → cluster `task` (trước đó FE nhận **404**).
- Contract impact: **additive** — 1 endpoint mới, không đổi DTO/route cũ.
- Migration: **Không**.
- Tests: TaskExecution **423** (+5: đóng hộ đúng + payload event, TNV bị 403 / PARISH được phép, version cũ 412
  & đóng lần hai 409, lý do < 5 ký tự 422, phiên không tồn tại 404) — xanh.
- Kiểm thử thật trên stack Docker: leader `ngan.nguyen@…` đóng phiên `09e78e07-…` → **200**, `status=CLOSED`,
  `version=2`, `ETag "2"`; TNV gọi → **403**; `If-Match "1"` sau khi đóng → **412**; sự kiện chảy tới
  `reporting_db.rm_attendance` (510.12 giờ). Sau kiểm thử đã khôi phục phiên về `OPEN` để giữ dữ liệu demo.

## 2026-12-02 (rev 26) — Bổ sung route gateway còn thiếu: kiểm kê kho, trả vật tư, no-show

- Branch: `feat/backend-workflow-improvements`
- Service: ApiGateway (YARP)
- Files: `ApiGateway/YarpApiGateway/appsettings.json`
- Change:
  - Thêm route `resource-parish-returns-route` → `/api/v1/parish-returns/{**catch-all}` (Resource).
  - Thêm route `resource-stocktakes-route` → `/api/v1/stocktakes/{**catch-all}` (Resource).
  - Thêm route `task-assignment-no-show-route` → `/api/v1/task-assignments/{assignmentId}/no-show` (Task).
  - Trước đó FE gọi 3 đường này qua gateway đều **404** dù service đã có endpoint
    (`ParishReturnEndpoints`, `StocktakeEndpoints`, `AssignmentEndpoints`).
- Contract impact: **additive** — chỉ mở đường qua gateway.
- Migration: **Không**.
- Kiểm thử thật (gateway 6102, token MO): `GET /stocktakes?seasonId=…` → **200**, `GET /parish-returns?seasonId=…`
  → **200** (0 dòng vì seed chưa có dữ liệu 2 luồng này).
- Ghi nhận còn thiếu (chưa sửa): **BE chưa có** `POST /api/v1/attendance/{attendanceId}/close` (FE
  `useCloseAttendanceSession` đang gọi → sẽ 404) — cần handler + audit khi muốn bật tính năng
  "trưởng khu đóng phiên hộ".

## 2026-12-02 (rev 25) — Sửa thiếu route gateway cho sổ quỹ & quyết toán chi thu

- Branch: `feat/backend-workflow-improvements`
- Service: ApiGateway (YARP)
- Files: `ApiGateway/YarpApiGateway/appsettings.json`
- Change:
  - Thêm 2 route còn thiếu về cluster `reporting`:
    `/api/v1/seasons/{seasonId}/fund-ledger/{**catch-all}` (P1-5) và
    `/api/v1/seasons/{seasonId}/finance-statement/{**catch-all}` (F-RPT-07).
  - Trước đó FE gọi qua gateway nhận **404** dù Reporting đã có endpoint (`FundLedgerEndpoints`,
    `FinanceStatementEndpoints`); chỉ gọi thẳng cổng service mới chạy.
- Contract impact: **additive** — không đổi endpoint/shape, chỉ mở đường qua gateway.
- Migration: **Không**.
- Kiểm thử thật trên stack Docker (sau rebuild gateway): `GET /seasons/{id}/fund-ledger` → **200**;
  `GET /seasons/{id}/finance-statement` mùa 2025 → `moneyIn = 80.000.000`, `fundBalance = 80.000.000`.

## 2026-12-02 (rev 24) — Catalog mẫu model 3D (`.glb`) do ADMIN quản lý (3D giai đoạn C)

- Branch: `feat/backend-workflow-improvements`
- Service: ParishCoordination (+ ApiGateway route)
- Files: `Domain/Entities/DesignAsset.cs` (mới), `Application/DesignAssets/DesignAssets.cs` (mới),
  `Infrastructure/Data/Configurations/DesignAssetConfiguration.cs` (mới),
  `Infrastructure/Repositories/DesignAssetRepository.cs` (mới), `Api/Endpoints/DesignAssetEndpoints.cs` (mới),
  `Data/ParishCoordinationDbContext.cs`, `Api/Program.cs`, `*/DependencyInjection.cs`,
  `ApiGateway/YarpApiGateway/appsettings.json`, migration `P2-15_DesignAssetCatalog`, tests `DesignAssetTests.cs`
- Change:
  - **Bảng `design_asset`**: `asset_code` (duy nhất, ổn định — chính là `assetId` trong scene), `asset_name`,
    `asset_category`, `glb_file_id`, `thumbnail_file_id`, kích thước thật (`numeric(8,3)`, 1 unit = 1 m),
    `anchor = BASE_CENTER`, `license`, `source_url`, `asset_status` (DRAFT/PUBLISHED/DEPRECATED), `version`.
    File `.glb`/thumbnail dùng file service với `purpose = DesignAsset`; DB **không** lưu blob.
  - **API:** `GET /api/v1/design-assets?status=&category=` (mọi vai trò; **mặc định chỉ PUBLISHED** — ADMIN thấy tất cả),
    `POST /api/v1/design-assets` (ADMIN, tạo DRAFT), `PATCH /api/v1/design-assets/{id}` (ADMIN, chỉ khi DRAFT),
    `POST /api/v1/design-assets/{id}/publish`, `POST /api/v1/design-assets/{id}/deprecate` (ADMIN).
  - **Bất biến khi đã PUBLISHED:** sửa nội dung mẫu đã phát hành → 422 `DESIGN_ASSET_IMMUTABLE` (phải tạo mẫu mới với
    `code` khác) — bản thiết kế đã duyệt không bị đổi nội dung sau lưng. `DEPRECATED` ngừng cho chọn mới, scene cũ vẫn mở.
  - Kiểm dữ liệu: `code` 2–50 ký tự `a-z0-9-` bắt đầu bằng chữ/số, tên ≤120, danh mục ≤60, mỗi chiều ∈ (0, 500] m,
    trùng code → 409 `DESIGN_ASSET_CODE_EXISTS`, sai định dạng → 422 với mã lỗi cụ thể.
  - Gateway: route `/api/v1/design-assets/{**catch-all}` → cluster `parish`.
- Contract impact: **additive** — 5 endpoint mới, 1 bảng mới; quyền ghi chỉ ADMIN.
- Migration: **Có 1** — `P2-15_DesignAssetCatalog` (ParishCoordination).
- Tests: ParishCoordination **357** (+7: ADMIN tạo DRAFT, chặn non-admin create/publish, mã trùng 409, mẫu đã phát hành
  bất biến + deprecate được, user thường chỉ thấy PUBLISHED, mã sai → 422) — xanh.
- Kiểm thử thật trên stack Docker: leader tạo → **403**; ADMIN tạo → **201 DRAFT**; trùng mã → **409**; leader list trước
  khi phát hành → rỗng; publish → **PUBLISHED**, leader thấy; PATCH mẫu đã phát hành → **422**; deprecate → **DEPRECATED**.
  Dữ liệu thử đã xoá.
- FE (cùng ngày): `fetchCatalogAssets` đọc catalog PUBLISHED rồi lấy presigned URL → trình dựng dùng `.glb` thật;
  trang `/parish/templates` (`TemplateAdminPage`) để ADMIN tải `.glb` + thumbnail, tạo mẫu, phát hành/ngừng dùng.

## 2026-12-02 (rev 23) — Lưu bản thiết kế 3D trên server + trường "hướng dẫn làm" của nhiệm vụ

- Branch: `feat/backend-workflow-improvements`
- Services: ParishCoordination (design scene), TaskExecution (work instructions), ApiGateway
- Files:
  - ParishCoordination: `Domain/Entities/WorkAreaScene.cs` (mới), `Domain/Entities/SceneVersion.cs` (mới),
    `Application/WorkAreas/Scenes/*` (mới: DTO, quy tắc kiểm tài liệu, repository interface, 4 handler),
    `Infrastructure/Data/Configurations/WorkAreaSceneConfiguration.cs` (mới),
    `Infrastructure/Repositories/WorkAreaSceneRepository.cs` (mới), `Data/ParishCoordinationDbContext.cs`,
    `Api/Endpoints/DesignSceneEndpoints.cs` (mới), `Api/Requests/SaveSceneRequest.cs` (mới),
    `Api/Program.cs`, `Application/DependencyInjection.cs`, `Infrastructure/DependencyInjection.cs`,
    migration `P2-14_WorkAreaDesignScene`
  - TaskExecution: `Domain/Tasks/WorkTask.cs`, `Application/Tasks/CreateTaskCommand.cs`, `TaskDto.cs`,
    `UpdateTaskCommand.cs`, `Api/Requests/CreateTaskRequest.cs`, `UpdateTaskRequest.cs`, `Api/Endpoints/TaskEndpoints.cs`,
    `Infrastructure/Data/Configurations/WorkTaskConfiguration.cs`, `Infrastructure/SystemExport/SystemExportSource.cs`,
    migration `P2-13_TaskWorkInstructions`
  - ApiGateway: `appsettings.json` (route `parish-scene-versions-route`)
  - Tests: `ParishCoordination.UnitTests/DesignSceneTests.cs` (mới, 8 test), `TaskExecution.UnitTests/Domain/WorkTaskTests.cs`
- Change:
  - **Bản thiết kế 3D lên server (giai đoạn B).** Trước đây trình dựng 3D chỉ lưu `localStorage`: trưởng khu dựng trên một
    máy thì máy khác và app TNV không thấy. Nay có:
    - `GET  /api/v1/work-areas/{id}/design-scene` → scene hiện tại (`revision`, `contentHash`, layers+items) hoặc **204**;
    - `PUT  /api/v1/work-areas/{id}/design-scene` → upsert **một transaction**: bản hiện tại + một `scene_version` bất biến
      khi nội dung thực sự đổi; `If-Match` lệch → **409 `SCENE_REVISION_CONFLICT`** kèm `currentRevision` (không ghi đè âm thầm);
      bấm Lưu nhiều lần với cùng nội dung (cùng `contentHash`) **không** tạo version rác;
    - `GET  /api/v1/work-areas/{id}/design-scene/versions` và `GET /api/v1/scene-versions/{id}` → lịch sử/ảnh chụp bất biến.
    - Bảng `work_area_scene` (PK `work_area_id`, `scene_json` **jsonb**, `revision` là concurrency token) + `scene_version`
      (unique `work_area_id + version_no`). Không sao chép file `.glb` — scene chỉ giữ `assetId`.
    - Kiểm phía server (không tin client): `schemaVersion` hỗ trợ, ≤100 layer, ≤5.000 item, id không trùng, `order` duy nhất,
      `layerId` phải tồn tại, transform hữu hạn, `scale ∈ (0, 1000]`, JSON ≤2 MB → 422 với mã lỗi cụ thể.
    - Quyền: ghi chỉ **trưởng khu của chính khu vực** (hoặc ADMIN/PARISH) — 403 `WORK_AREA_ACCESS_DENIED`; đọc cho mọi vai trò
      **cùng giáo xứ**; mùa đã `ARCHIVED` → 409.
    - Gateway: thêm route `/api/v1/scene-versions/{**catch-all}` → cluster `parish` (work-areas đã có catch-all sẵn).
  - **Trường `work_instructions` (hướng dẫn làm) của nhiệm vụ.** Tách khỏi `completion_criteria` (điều kiện nghiệm thu):
    nhiệm vụ sinh ra từ một lớp thiết kế 3D mang theo hướng dẫn thi công của lớp đó. Có trong `POST /work-areas/{id}/tasks`,
    `PATCH /tasks/{id}`, `TaskDto.workInstructions` (tối đa 4000 ký tự, mã lỗi `TASK_WORK_INSTRUCTIONS_INVALID`), và được
    thêm vào allowlist export hệ thống.
- Contract impact: **additive** — 4 endpoint mới, 2 bảng mới, 1 trường mới trong `TaskDto`/create/update request. Không đổi
  route/payload cũ.
- Migration: **Có 2** — `P2-14_WorkAreaDesignScene` (ParishCoordination), `P2-13_TaskWorkInstructions` (TaskExecution).
- Tests: ParishCoordination **350** (+8: lưu lần đầu, lưu trùng nội dung, tăng revision, 409 khi If-Match cũ, chặn leader khu
  khác, 3 kiểu tài liệu sai → 422), TaskExecution **418** (+2: giữ hướng dẫn tách khỏi tiêu chí, PATCH chỉ đổi khi được gửi)
  — xanh; full solution build 0 warning.
- Kiểm thử thật trên stack Docker: 204 → PUT (ETag `"1"`) → PUT trùng (không tạo version) → PUT đổi (ETag `"2"`) → PUT với
  `If-Match: "1"` → **409**, lịch sử 2 version, snapshot 200, tài liệu sai → **422**; tạo task + PATCH + GET đều trả
  `workInstructions` đúng. Dữ liệu thử đã xoá.
- Việc cần làm thêm (không chặn dùng): thumbnail/render khi Lưu (spec B6), catalog `.glb` do ADMIN quản lý (giai đoạn C).

## 2026-12-02 (rev 22) — Sửa lỗi bật push làm service không khởi động được

- Branch: `feat/backend-workflow-improvements`
- Service: NotificationAudit
- Files: `NotificationAudit.Infrastructure/DependencyInjection.cs`
- Change:
  - Bỏ `.AddStandardResilienceHandler(...)` khỏi `HttpClient<IPushSender, ExpoPushSender>`. Handler chuẩn của
    Microsoft yêu cầu `Retry.MaxRetryAttempts >= 1`; đặt `0` (để "không retry") khiến `ValidateOnStart` ném
    `OptionsValidationException: MaxRetryAttempts ... must be between 1 and 2147483647` và **service chết ngay khi
    `Push:Enabled=true`** → push thực tế chưa từng chạy được.
  - Nay dùng `AddHttpClient` thuần với `Timeout = 10s`: đúng ý đồ best-effort, không retry (tránh gửi trùng thông báo),
    lỗi mạng thì hộp thư in-app vẫn là nguồn sự thật.
- Contract impact: **không** — chỉ cấu hình nội bộ.
- Migration: **Không**.
- Tests: phát hiện bằng kiểm thử thật (bật push trỏ về listener cục bộ, tạo task + phân công TNV → nhận đúng payload);
  build 0 warning; NotificationAudit 168 test xanh.

## 2026-12-02 (rev 21) — Push mang `notificationId` để app đánh dấu đã đọc khi chạm

- Branch: `feat/backend-workflow-improvements`
- Service: NotificationAudit
- Files: `NotificationAudit.Application/Notifications/DeviceTokens.cs` (`PushMessage` + `NotificationId`),
  `NotificationAudit.Application/Notifications/PushDispatcher.cs`, `NotificationAudit.Infrastructure/Notifications/ExpoPushSender.cs`,
  test `tests/NotificationAudit.UnitTests/DeviceTokenTests.cs`
- Change:
  - Payload push gửi Expo có thêm `data.notificationId` (id thông báo trong hộp thư in-app) bên cạnh
    `referenceType/referenceId` đã có.
  - Nhờ vậy app, khi người dùng **chạm** thông báo trên khay, gọi `POST /notifications/{id}/read` để badge/tab Thông báo
    sạch ngay — trước đây phải mở tab Thông báo mới thấy nội dung và tự đánh dấu.
  - `NotificationId` là tham số tuỳ chọn (`= null`) nên mọi chỗ tạo `PushMessage` cũ vẫn hợp lệ.
- Contract impact: **additive** — chỉ thêm trường trong payload đẩy sang Expo; API công khai không đổi.
- Migration: **Không**.
- Tests: NotificationAudit **168** xanh (thêm assert `NotificationId` trong test dispatcher); build 0 warning.

## 2026-12-02 (rev 20) — Push tới điện thoại (P2-6, phần server)

- Branch: `feat/backend-workflow-improvements`
- Service: NotificationAudit
- Files: `NotificationAudit.Domain/Notifications/DeviceToken.cs` (mới),
  `NotificationAudit.Application/Notifications/DeviceTokens.cs` (mới), `PushDispatcher.cs` (mới), `DependencyInjection.cs`,
  `NotificationAudit.Infrastructure/Notifications/DeviceTokenStore.cs` (mới), `DeviceTokenConfiguration.cs` (mới),
  `ExpoPushSender.cs` (mới), `Infrastructure/Events/NotificationEventStore.cs`, `Infrastructure/DependencyInjection.cs`,
  `Data/NotificationAuditDbContext.cs`, `NotificationAudit.Api/Endpoints/NotificationAuditEndpoints.cs`,
  migration `P2-06_DeviceToken`, tests `DeviceTokenTests.cs`
- Change:
  - **Bảng `device_token`**: mỗi điện thoại đăng ký một token (platform IOS/ANDROID/WEB); đăng ký lại chỉ làm mới token
    (kể cả đổi tài khoản trên cùng máy), đăng xuất thì **revoke** (giữ dòng để kiểm tra lịch sử). Token duy nhất toàn hệ thống.
  - **API:** `POST /api/v1/notifications/devices` (đăng ký) và `DELETE /api/v1/notifications/devices/{token}` (huỷ) —
    chỉ chủ token huỷ được, token lạ là no-op.
  - **Gửi push:** sau khi thông báo trong app được ghi và commit, `PushDispatcher` gửi push tới các token **đang hoạt động**
    của người nhận qua **Expo Push API** (`IPushSender`; bật bằng `Push:Enabled=true`, mặc định tắt → dùng `DisabledPushSender`).
    Push là best effort: lỗi mạng/thiết bị **không** làm hỏng ingestion, không retry để tránh gửi trùng.
  - Nhờ vậy app không phải poll mỗi 60s; hộp thư trong app vẫn là nguồn sự thật khi không có token/mất mạng.
- Contract impact: **additive** — 2 endpoint mới, 1 bảng mới; thêm mã lỗi `DEVICE_TOKEN_INVALID`, `AUTH_REQUIRED`.
- Migration: **Có 1** — `P2-06_DeviceToken` (NotificationAudit).
- Tests: NotificationAudit **168** (+4: đăng ký/refresh, platform lạ + người chưa đăng nhập bị chặn, revoke đúng chủ,
  dispatcher chỉ gửi token active và im lặng khi tắt push) — xanh; full BE 1532 xanh; build 0 warning.
- Follow-up (còn lại của P2-6, phía app): mobile gọi `POST /notifications/devices` sau khi đăng nhập (Expo
  `getExpoPushTokenAsync`), gọi `DELETE` khi đăng xuất, và **hàng đợi offline** cho báo cáo tiến độ/ảnh khi sóng yếu.

## 2026-12-02 (rev 19) — Sửa quyền: **leader của task** (không phải trưởng khu) báo cáo vật tư dư

- Branch: `feat/backend-workflow-improvements`
- Services: Resource + TaskExecution (snapshot)
- Files: `TaskExecution.Contracts/Events/TaskScopeSnapshot.cs` (thêm `CreatedByUserId`),
  `TaskExecution.Infrastructure/Events/TaskSnapshotMapper.cs`, `Resource.Domain/Scope/TaskProjection.cs`
  (`TaskSnapshot.CreatedByUserId`, `TaskProjection.CreatedByUserId`), `Resource.Application/Scope/ScopeReplication.cs`,
  `Resource.Application/Inventory/MaterialReportHandlers.cs`, `Resource.Infrastructure/Data/Configurations/TaskProjectionConfiguration.cs`,
  migration `20261201170639_TaskLeaderOnProjection`, test `Inventory/MaterialReportTests.cs`, `Fakes`
- Change:
  - Quyền báo cáo vật tư dư đổi từ **trưởng khu** (`work_area.leader_user_id`) sang **leader CỦA VIỆC** —
    `task.created_by_user_id` (người lập/phụ trách task). Trưởng khu không phải người lập việc thì không báo cáo được.
  - Để Resource biết người lập việc: `TaskScopeSnapshot` mang thêm `CreatedByUserId`, projection `task_projection`
    thêm cột `created_by_user_id` (nullable, migration) — snapshot cũ thiếu trường vẫn áp dụng được.
  - Giữ nguyên kiểm soát: TNV của việc vẫn báo cáo được; việc `CANCELLED` vẫn do assignee hoặc MO của khu;
    **chỉ MO nghiệm thu mới đổi tồn kho**, phần dư về kho **của khu** (`TASK_RETURN`).
- Contract impact: **additive** — `TaskScopeSnapshot` thêm trường tuỳ chọn; `POST /tasks/{id}/material-reports` giữ
  nguyên endpoint/role, chỉ đổi điều kiện chủ thể.
- Migration: **Có 1** — `TaskLeaderOnProjection` (Resource: `task_projection.created_by_user_id`).
- Tests: Resource **282** (test đổi sang: leader của việc báo cáo → MO nghiệm thu → 16 đơn vị về kho khu; trưởng khu và
  leader của việc khác bị 403) — xanh; full BE 1528 xanh; build 0 warning.
- Follow-up: FE hiện thẻ “Vật tư dư sau khi xong việc” trên trang chi tiết việc (đường LEADER); backend từ chối người
  không phải leader của việc với `MATERIAL_REPORT_NOT_ASSIGNEE`.

## 2026-12-02 (rev 18) — Trưởng khu được báo cáo vật tư dư của việc đã xong

- Branch: `feat/backend-workflow-improvements`
- Service: Resource
- Files: `Resource.Application/Inventory/MaterialReportHandlers.cs`, `Resource.Api/Endpoints/MaterialReportEndpoints.cs`,
  `tests/Resource.UnitTests/Inventory/MaterialReportTests.cs`
- Change:
  - Kiểm tra nghiệp vụ “việc xong thì ai trả vật tư dư?”: trước đây **chỉ TNV có assignment ACCEPTED** được nộp báo cáo
    vật tư; trưởng khu (người thực tế giữ dụng cụ/vật tư dư) **không có đường nào** trả lại. Phần dư chỉ về kho **của khu**
    (`TASK_RETURN`) khi **MO nghiệm thu** báo cáo — không tự chuyển về kho tổng.
  - Nay `POST /api/v1/tasks/{taskId}/material-reports` cho phép thêm **LEADER của chính khu** (so `scope.LeaderUserId`),
    vẫn giữ nguyên kiểm soát: MO nghiệm thu mới đổi tồn kho (BR-46..49), `allocated_quantity` không bị sửa (BR-51).
    Việc `CANCELLED` giữ nguyên quy tắc cũ (assignee hoặc MO của khu).
- Contract impact: **additive** — endpoint nhận thêm role `LEADER`; thông điệp lỗi `MATERIAL_REPORT_NOT_ASSIGNEE` mở rộng
  (vẫn cùng mã).
- Migration: Không.
- Tests: Resource **282** (+1: trưởng khu báo cáo dư → MO nghiệm thu → 16 đơn vị quay lại tồn khu, trưởng khu khác bị chặn) — xanh.
- Follow-up: FE đã có thẻ “Vật tư dư sau khi xong việc” + dialog báo cáo trong trang chi tiết việc (LEADER).

## 2026-12-01 (rev 17) — Thu dọn phải có báo cáo vật tư (P2-10) + “còn vướng gì” trước khi trả vật tư (P2-5)

- Branch: `feat/backend-workflow-improvements`
- Services: TaskExecution, Resource
- Files:
  - `TaskExecution.Domain/Tasks/WorkTask.cs` (`MaterialReportReceived`), `WorkTask.Completion.cs`
    (`MarkMaterialReportReceived`, chặn `ReviewCompletion`), `Infrastructure/Tasks/MaterialReportConsumer.cs` (mới),
    `Infrastructure/DependencyInjection.cs`, `Infrastructure/Data/Configurations/WorkTaskConfiguration.cs`,
    migration `P2-10_TaskMaterialReportFlag`, test `Domain/TaskCompletionTests.cs`
  - `Resource.Application/Inventory/StockBlockers.cs` (mới), `DependencyInjection.cs`,
    `Resource.Api/Endpoints/InventoryEndpoints.cs`, test `Inventory/AllocationTests.cs`
- Change:
  - **P2-10 thu dọn phải báo cáo vật tư:** task-service nghe `material-report.submitted` của Resource và đánh dấu
    `task.material_report_received`. Việc `DISMANTLE` **không thể được nghiệm thu hoàn thành** khi chưa có báo cáo vật tư
    → 409 `TASK_MATERIAL_REPORT_REQUIRED` (từ chối trả về sửa thì vẫn được). Nhờ vậy dụng cụ/vật tư thu hồi sau tháo dỡ
    không bị bỏ sót. Consumer bật bằng `MaterialReports:ConsumeEnabled` (cùng cơ chế các consumer khác); xử lý lặp an toàn
    (event redelivery) và bỏ qua payload hỏng bằng `FormatException` (message độc không retry).
  - **P2-5 “còn vướng gì”:** `GET /api/v1/work-areas/{workAreaId}/stock-blockers` (MO/LEADER/PARISH) trả về từng vật tư
    đang bị giữ: nhu cầu, tồn xác nhận, đã phân bổ, còn tự do, và **danh sách task đang giữ** phần đã phân bổ. Cuối mùa
    MO biết phải nghiệm thu báo cáo vật tư của việc nào trước khi trả vật tư về kho tổng, thay vì nhận 409 chung chung.
- Contract impact: **additive** — 1 endpoint mới, 1 trường `materialReportReceived` (nội bộ + có thể trả trong TaskDto sau),
  thêm mã lỗi `TASK_MATERIAL_REPORT_REQUIRED`, `STOCK_BLOCKERS_DENIED`.
- Migration: **Có 1** — `P2-10_TaskMaterialReportFlag` (TaskExecution: `task.material_report_received` default false).
- Tests: TaskExecution **416** (+1: chặn nghiệm thu thu dọn khi chưa có báo cáo, cho phép sau khi có), Resource **281**
  (+1: danh sách vật tư còn vướng kèm task giữ hàng) — xanh; full BE 1528 xanh; build 0 warning.
- Follow-up: FE đã hiện khung “Còn vướng” trong dialog tạo phiếu trả vật tư. **Còn lại duy nhất: P2-6** (push server +
  hàng đợi offline cho app mobile) — cần hạ tầng FCM/APNs + lưu offline trong app, nên làm thành nhánh riêng.

## 2026-12-01 (rev 16) — Đồ mượn bù vào thiếu hụt vật tư (P2-3)

- Branch: `feat/backend-workflow-improvements`
- Service: Resource
- Files: `Resource.Domain/Contributions/BorrowedItem.cs` (thêm `MaterialId` + `Accept(..., materialId)`),
  `Resource.Domain/Inventory/InventoryCalculator.cs`, `Resource.Application/Inventory/IInventoryStore.cs`,
  `Resource.Application/Inventory/InventoryReader.cs`, `Resource.Application/Contributions/BorrowedItemHandlers.cs`
  (`AcceptLoanOfferCommand.MaterialId`, DTO trả `materialId`), `Resource.Api/Requests/BorrowedItemRequests.cs`,
  `Resource.Api/Endpoints/BorrowedItemEndpoints.cs`, `Resource.Infrastructure/Inventory/InventoryStore.cs`,
  `Resource.Infrastructure/Data/Configurations/BorrowedItemConfigurations.cs`, migration `P2-03_BorrowedMaterialLink`,
  tests `InventoryCalculatorTests`, `BorrowedItemTests`, `Fakes`
- Change:
  - **Đồ mượn gắn được vật tư trong danh mục:** khi MO nhận chào cho mượn (`POST /loan-offers/{id}/accept`) có thể chọn
    `materialId` cho món đồ; `BorrowedItemDto` trả thêm `materialId`. Đồ ngoài danh mục vẫn nhận bình thường (không gắn).
  - **Thiếu hụt trừ phần đã mượn:** `InventoryCalculator.Calculate` nhận thêm `borrowedAvailable`; `InventoryReader` lấy
    tổng đồ mượn theo (khu, vật tư) từ các món `ACCEPTED/ISSUED/IN_USE` đã gắn vật tư
    (`IInventoryStore.GetBorrowedTotalsAsync`). Nhờ vậy giáo xứ **không mua lại** phần giáo dân đã cho mượn, và đồ mượn
    **không bao giờ** vào tồn kho/ledger (chỉ bù nhu cầu). Khi trả đồ (RETURNED) phần bù tự mất.
  - Guard mua hiện có (`PurchaseShortageGuard`) dùng cùng con số thiếu hụt nên cũng không đặt mua trùng.
- Contract impact: **additive** — `AcceptLoanOfferRequest` thêm `materialId` (tuỳ chọn), `BorrowedItemDto` thêm
  `materialId`; không đổi mã lỗi cũ (thêm `LOAN_MATERIAL_INVALID` cho id rỗng).
- Migration: **Có 1** — `P2-03_BorrowedMaterialLink` (Resource: `borrowed_item.material_id`, nullable cho dữ liệu cũ).
- Tests: Resource **280** (+4: bảng bù thiếu hụt theo đồ mượn, gắn/không gắn vật tư khi nhận chào) — xanh; full BE 1526 xanh.
- Follow-up: FE đã có ô chọn vật tư trong dialog nhận chào. Báo cáo vật tư của Reporting vẫn chưa có cột “đã mượn”
  (cần event `material.borrowed.changed` + read model) — ghi nhận cho vòng sau cùng P2-5/P2-6/P2-10.

## 2026-12-01 (rev 15) — Kiểm kê thêm vật tư “ngoài sổ” (P2-4)

- Branch: `feat/backend-workflow-improvements`
- Service: Resource
- Files: `Resource.Domain/Inventory/Stocktake.cs` (`AddOffBookItem`),
  `Resource.Application/Inventory/StocktakeHandlers.cs` (`AddStocktakeItemCommand` + handler),
  `Resource.Application/DependencyInjection.cs`, `Resource.Api/Requests/StocktakeRequests.cs`,
  `Resource.Api/Endpoints/StocktakeEndpoints.cs`, `tests/Resource.UnitTests/Inventory/StocktakeTests.cs`
- Change:
  - `POST /api/v1/stocktakes/{stocktakeId}/items` (MO của khu / PARISH, If-Match): thêm một vật tư **chưa có trong sổ**
    (tồn hệ thống 0) vào phiên kiểm kê đang `DRAFT`, để đếm được hàng có thực mà hệ thống ghi 0 (hàng được tặng chưa
    nhập sổ, hàng sót sổ — đúng ca “kê khống” cần phát hiện). Khi duyệt, phần chênh lệch được ghi
    `ADJUSTMENT_SURPLUS` như mọi dòng khác.
  - Chặn trùng vật tư trong cùng phiên (`STOCKTAKE_DUPLICATE_MATERIAL`), chặn vật tư ngừng dùng
    (`MATERIAL_INACTIVE`) và vật tư không tồn tại (`MATERIAL_UNKNOWN`); vẫn giữ trần số dòng của một phiên.
- Contract impact: **additive** — 1 endpoint mới.
- Migration: Không (dùng bảng `stocktake_item` sẵn có).
- Tests: Resource **276** (+2: thêm dòng ngoài sổ rồi đếm/duyệt ghi tồn; vật tư ngừng dùng bị chặn) — xanh.
- Follow-up: FE đã có nút “Thêm vật tư” ở phiên DRAFT. Còn lại của audit: P2-3 (đồ mượn giảm thiếu hụt + vào báo cáo
  vật tư — cần thêm `MaterialId` vào `BorrowedItem` + migration + mobile), P2-5 (endpoint tổng hợp “còn vướng gì”
  trước khi verify), P2-6 (push/offline mobile), P2-10 (thu dọn bắt buộc báo cáo vật tư — cần event
  Resource → TaskExecution + cột đánh dấu trên task).

## 2026-12-01 (rev 14) — Sổ quỹ + NO_SHOW/waitlist + báo cáo quyết toán + thông báo 3 luồng + chặn tự duyệt + TNV tự huỷ đơn

- Branch: `feat/backend-workflow-improvements`
- Services: Reporting, Resource, TaskExecution, NotificationAudit
- Files:
  - `Reporting.Domain/Finance/FundTransaction.cs` (mới), `Reporting.Domain/Finance/SeasonFinanceStatement.cs`
  - `Reporting.Application/Finance/FundLedgerContracts.cs`, `FundLedgerHandlers.cs` (mới),
    `FinanceStatementContracts.cs`, `FinanceStatementHandlers.cs`, `DependencyInjection.cs`
  - `Reporting.Infrastructure/Finance/FundLedgerStore.cs` (mới), `Data/ReportingDbContext.cs`,
    `Data/Configurations/FundTransactionConfiguration.cs` (mới), `Data/Configurations/SeasonFinanceStatementConfiguration.cs`,
    migration `P1-05_FundLedger`
  - `Reporting.Api/Endpoints/FundLedgerEndpoints.cs` (mới), `ReportingEndpoints.cs`, `ReportEndpoints.cs`,
    `Requests/FundLedgerRequests.cs` (mới)
  - `Reporting.Contracts/Events/FinanceStatementEvents.cs` (mới)
  - `Reporting.Application/Reports/ReportScope.cs`, `Reports/ReportHandlers.cs`,
    `Reporting.Infrastructure/Exports/ReportFileRenderer.cs`
  - `Resource.Contracts/Events/StocktakeEvents.cs`, `ParishReturnEvents.cs` (mới)
  - `Resource.Application/Inventory/StocktakeHandlers.cs`, `ParishReturnHandlers.cs`,
    `Purchases/PurchaseRequestHandlers.cs`
  - `TaskExecution.Domain/Assignments/TaskAssignment.cs` (+`NO_SHOW`), `Application/Assignments/AssignmentService.cs`,
    `Application/Assignments/TaskApplications.cs`, `Api/Endpoints/AssignmentEndpoints.cs`, `ApplicationEndpoints.cs`,
    `TaskExecution.Contracts/Events/TaskIntegrationEvent.cs`
  - `NotificationAudit.Application/Events/UpstreamWorkflowNotifications.cs`, `IntegrationEventIngestion.cs`,
    `NotificationAudit.Infrastructure/Deadlines/NotificationAudienceResolver.cs`
- Change:
  - **P1-5 sổ quỹ thu/chi (mới):** bảng `fund_transaction` (kind INCOME/EXPENSE, category DONATION/PURCHASE/REFUND/OTHER,
    số tiền > 0, ngày phát sinh, người chi/nhận, người giao dịch, **số phiếu bắt buộc với khoản chi**, nội dung).
    API mới `/api/v1/seasons/{id}/fund-ledger` (GET list + `/summary`), POST ghi khoản, POST `/{id}/void` (huỷ kèm lý do
    10–300 ký tự — sổ **append-only**, không xoá dòng). Chỉ giáo xứ (PARISH) ghi/huỷ; LEADER/MO đọc.
    Khoá ghi khi mùa đã ARCHIVED (`SEASON_ARCHIVED`) hoặc quyết toán đã công bố (`FINANCE_STATEMENT_PUBLISHED`).
    Quyết toán thêm `fundIncome`/`fundExpense`/`fundBalance` (đóng băng khi công bố) → “số dư quỹ” thật thay vì chỉ đối chiếu.
  - **P2-2 NO_SHOW (trả suất):** `AssignmentStatus.NoShow`; `POST /api/v1/task-assignments/{id}/no-show` (LEADER,
    If-Match, lý do 1–500 ký tự) → người vắng mặt **không còn giữ suất**, đơn đăng ký đang chờ duyệt được bình thường.
    (Danh sách chờ chính là các application `PENDING`.)
  - **P2-9 báo cáo quyết toán:** `ReportType.Finance` + `GET /api/v1/reports/finance` + xuất XLSX/PDF/CSV: số đã chốt
    (hoặc bản nháp) + từng dòng sổ quỹ + tổng `fundBalance`; vai trò PARISH/LEADER/MO.
  - **P2-8 thông báo 3 luồng mới:** Resource phát `material.stocktake.reviewed`, `material.parish-return.decided`;
    Reporting phát `reporting.finance-statement.published`. NotificationAudit tạo thông báo cho người đếm, MO gửi phiếu
    trả và (bản công bố) cho trưởng khu + ban vật tư của giáo xứ.
  - **P2-12 chặn tự duyệt:** người lập đơn mua không được tự duyệt/từ chối → 409 `PURCHASE_SELF_APPROVAL_DENIED`.
  - **P2-7 TNV tự huỷ đơn:** `POST /api/v1/task-applications/{id}/cancel` (VOLUNTEER, If-Match) — chỉ đơn `PENDING`
    của chính mình; ghi event `task.assignment.responded` với quyết định `CANCELLED`.
- Contract impact: **additive** — 1 bảng + 6 endpoint mới, 1 loại báo cáo mới, thêm giá trị enum `NO_SHOW`,
  `SeasonFinanceStatementDto` thêm 3 field, thêm mã lỗi `FUND_TRANSACTION_*`, `SEASON_ARCHIVED`,
  `PURCHASE_SELF_APPROVAL_DENIED`, `TASK_APPLICATION_ACCESS_DENIED`, `TASK_APPLICATION_INVALID_STATE`.
- Migration: **Có 1** — `P1-05_FundLedger` (Reporting: bảng `fund_transaction` + 3 cột quỹ ở `season_finance_statement`).
- Tests: Reporting **96** (+12: sổ quỹ, báo cáo Finance), Resource **274** (+1 chặn tự duyệt), TaskExecution **415**
  (+5: NO_SHOW, huỷ đơn đăng ký), NotificationAudit 164, ParishCoordination 342, Readiness 52, Identity 165,
  Platform 12 — tất cả xanh; solution build 0 warning.
- Follow-up: mobile cần nút “Huỷ đơn đăng ký” + nhãn `NO_SHOW`; còn lại của audit: P2-3 (đồ mượn trong báo cáo vật tư),
  P2-4 (kiểm kê thêm dòng ngoài sổ), P2-5 (checklist “còn vướng gì” trước khi verify), P2-6 (push/offline mobile),
  P2-10 (thu dọn bắt buộc báo cáo vật tư).

## 2026-12-01 (rev 13) — Vá lỗ hổng vòng đời mùa (P1-1, P1-2/P1-4, P1-3, P2-11)

- Branch: `feat/backend-workflow-improvements`
- Services: Resource, ParishCoordination, Reporting, TaskExecution
- Files:
  - `Resource.Domain/Inventory/Stocktake.cs`, `StocktakeConfigurations.cs`, `StocktakeContracts.cs`,
    `Resource.Application/Inventory/StocktakeHandlers.cs`, `StocktakeRequests.cs`, `StocktakeEndpoints.cs`
  - `ParishCoordination.Domain/Entities/Season.cs`, `Entities/WorkArea.cs`
  - `ParishCoordination.Application/Seasons/SeasonDto.cs`, `Seasons/Commands/SettleSeason/*` (mới),
    `Seasons/Commands/ArchiveSeason/ArchiveSeason{Result,CommandHandler}.cs`, `DependencyInjection.cs`
  - `ParishCoordination.Infrastructure/Data/Configurations/SeasonConfiguration.cs`,
    `Lifecycle/LifecycleEventProcessor.cs`, migrations `P1-02_SeasonSettlement`
  - `ParishCoordination.Api/Endpoints/SeasonEndpoints.cs`, `Endpoints/WorkAreaEndpoints.cs`
  - `ParishCoordination.Application/WorkAreas/Commands/ConfirmNoWork/*` (mới)
  - `Reporting.Application/Finance/FinanceStatementHandlers.cs`
  - `TaskExecution.Application/Tasks/TaskScheduleRules.cs`
  - Migrations: `Resource.Infrastructure/Migrations/*_P1-01_StocktakeSelfApproval`,
    `ParishCoordination.Infrastructure/Migrations/*_P1-02_SeasonSettlement`
- Change:
  - **P1-1 kiểm kê tự duyệt:** người đếm vẫn được duyệt phiếu của mình (giáo xứ nhỏ hay thiếu người) nhưng **bắt buộc
    ghi lý do 10–500 ký tự**; lý do lưu ở `stocktake.self_approval_reason` và trả trong `StocktakeDto.selfApprovalReason`.
    Thiếu lý do → 400 `STOCKTAKE_SELF_APPROVAL_REASON_REQUIRED`. `POST /stocktakes/{id}/approve` nhận body mới
    `{ version, selfApprovalReason }`.
  - **P1-2/P1-4 tất toán trước khi lưu trữ:** `christmas_season` thêm `settled_at`, `settled_by_user_id`; endpoint mới
    `POST /api/v1/seasons/{seasonId}/settle` (PARISH/ADMIN, If-Match). `POST /archive` chỉ chạy khi mùa `COMPLETED`
    **và đã tất toán**, nếu chưa → 409 `SEASON_NOT_SETTLED` (ARCHIVED là chỉ-đọc toàn hệ thống nên không thể “lưu trữ
    non”). `SeasonDto` trả thêm `settledAt`, `settledByUserId`.
  - **P1-2 công bố chi thu:** `publishFinanceStatement` chỉ cho phép khi mùa ở `READY`/`COMPLETED` (nếu không →
    409 `FINANCE_SEASON_NOT_FINISHED`), tránh công bố số tiền giữa mùa rồi không sửa được.
  - **P1-3 khu vực 0 đầu việc:** `WorkArea.ReconcileExecution` đưa khu về `READINESS_REVIEW` khi đếm xác nhận
    `eligibleTasks = 0` (trước đây kẹt `IN_PROGRESS` vĩnh viễn → mùa không thể chốt); thêm endpoint
    `POST /api/v1/work-areas/{id}/confirm-no-work` (PARISH/ADMIN, If-Match) cho khu chỉ quyên góp/đã gộp.
    `LifecycleEventProcessor` chấp nhận `eligible == 0` khi reconcile.
  - **P2-11 múi giờ:** `TaskScheduleRules` so sánh ngày theo **UTC+7** (lịch Việt Nam) thay vì `UtcDateTime`, hết cảnh
    task 01:00 sáng bị coi là “trước ngày bắt đầu khu”.
- Contract impact: **additive** — 1 endpoint mới (`/seasons/{id}/settle`), 1 endpoint mới
  (`/work-areas/{id}/confirm-no-work`), `approve` stocktake nhận thêm field tuỳ chọn, `SeasonDto` thêm 2 field,
  thêm mã lỗi `SEASON_NOT_SETTLED`, `FINANCE_SEASON_NOT_FINISHED`, `STOCKTAKE_SELF_APPROVAL_REASON_REQUIRED`.
- Migration: **Có 2** — `P1-01_StocktakeSelfApproval` (Resource), `P1-02_SeasonSettlement` (ParishCoordination).
- Tests: Resource 273, ParishCoordination **342** (+8: settle handler/domain, zero-task, confirm-no-work),
  Reporting **84** (+1 chặn công bố khi mùa chưa xong), TaskExecution 410, Readiness 52, Identity 165,
  NotificationAudit 164 — tất cả xanh; solution build 0 warning.
- Follow-up: FE đã có dialog tất toán + checklist chặn, nút “xác nhận không có việc” ở bảng khu, lý do tự duyệt kiểm kê.
  Còn lại (chưa làm): thông báo cho 3 luồng mới, export bản chi thu, sổ quỹ (P1-5), phiếu kiểm kê thêm dòng ngoài sổ.

## 2026-12-01 (rev 12) — F-TSK-24 việc thu dọn/tháo dỡ cuối mùa (`TaskType.DISMANTLE`)

- Branch: `feat/backend-workflow-improvements`
- Service: TaskExecution + ParishCoordination + Resource/Readiness/Reporting (projection)
- Files:
  - `TaskExecution.Domain/Tasks/TaskEnums.cs`, `WorkTask.Completion.cs`
  - `TaskExecution.Application/Tasks/CreateTaskCommand.cs`, `TaskScheduleRules.cs`
  - `TaskExecution.Api/Requests/CreateTaskRequest.cs`, `Endpoints/TaskEndpoints.cs`
  - `TaskExecution.Infrastructure/Tasks/WorkAreaTaskCountReader.cs`
  - `ParishCoordination.Infrastructure/Lifecycle/LifecycleEventProcessor.cs`
  - `Resource/Readiness/Reporting.Domain/Scope/TaskProjection.cs` (`ProjectedTaskType.Dismantle`)
  - `Reporting.Application/Ingestion/IntegrationEventHandler.cs`
  - `tests/TaskExecution.UnitTests/Application/CreateTaskCommandHandlerTests.cs`
- Change:
  - **Loại việc mới `DISMANTLE`** (tháo dỡ/thu dọn sau buổi lễ). `POST /api/v1/work-areas/{id}/tasks` nhận
    `taskType` tuỳ chọn (`WORK` mặc định — chỉ `WORK|DISMANTLE` được tạo tay; `PURCHASE|CORRECTIVE` vẫn do hệ thống).
  - **Lịch:** việc `DISMANTLE` được đặt hạn **sau** hạn khu/mùa (thu dọn thường diễn ra sau lễ); vẫn phải bắt đầu
    trong mùa và sau ngày bắt đầu khu.
  - **Không chặn “Chốt mùa”:** `LifecycleEventProcessor.ReconcileAreaAsync` bỏ qua task `DISMANTLE` khi đếm
    eligible/completed, và `GET /internal/work-area-task-counts` cũng loại chúng → việc dọn dẹp không giữ khu ở
    trạng thái chưa xong.
  - **Snapshot/event:** `TaskScopeSnapshot` nhận `DISMANTLE`; `task.completion.reviewed` với loại này vẫn được
    Reporting ghi nhận đóng góp (trước đây bị 422 `EVENT_PAYLOAD_INVALID`).
  - Vòng đời còn lại giống việc thường (OPEN → NOT_STARTED → IN_PROGRESS → SUBMITTED → COMPLETED); vật tư dư sau
    tháo dỡ đi qua báo cáo vật tư của task (F-RES-17) và/hoặc phiếu trả về kho tổng (F-RES-23).
- Contract impact: **additive** — thêm giá trị enum `taskType=DISMANTLE` và field tuỳ chọn `taskType` ở create (default `WORK`).
- Migration: Không (enum lưu dạng text, không đổi cột).
- Tests: TaskExecution **410/410** (thêm 3: tạo việc thu dọn sau hạn khu, chặn tạo loại khác, giữ test lịch cũ);
  ParishCoordination 334, Resource 273, Readiness 52, Reporting 83 — tất cả xanh.
- Follow-up: FE tạo/chọn loại “Việc thu dọn cuối mùa” + nhãn danh sách; mobile hiện đúng nhãn. Chưa có checklist mẫu riêng.

## 2026-12-01 (rev 11) — F-RPT-07 công bố chi thu (quyết toán mùa)

- Branch: `feat/backend-workflow-improvements`
- Service: **Reporting** + **Resource**
- Files:
  - Reporting.Domain/Finance/SeasonFinanceStatement.cs (mới)
  - Reporting.Application/Finance/FinanceStatementContracts.cs, FinanceStatementHandlers.cs (mới),
    Reporting.Application/DependencyInjection.cs
  - Reporting.Infrastructure/Finance/FinanceStatementStore.cs (mới),
    Resource/ResourceFinanceTotalsClient.cs, Resource/UnavailableFinanceTotalsClient.cs (mới),
    Data/Configurations/SeasonFinanceStatementConfiguration.cs (mới), Data/ReportingDbContext.cs, DependencyInjection.cs
  - Reporting.Api/Requests/FinanceStatementRequests.cs, Endpoints/FinanceStatementEndpoints.cs (mới),
    Endpoints/ReportingEndpoints.cs, appsettings.json (`ResourceClient:BaseAddress` = 6103)
  - Reporting.Infrastructure/Data/Migrations/*_F-RPT-07_SeasonFinanceStatement*.cs (+ snapshot)
  - Resource: `InternalFinanceQueries.cs`, `InternalFinanceEndpoints.cs` (mới),
    `IParishPurchaseStore/ISelfPurchaseStore` + store (thêm `TotalCostAsync`),
    `ResourceEndpoints.cs`, `Resource.Application/DependencyInjection.cs`
  - tests/Reporting.UnitTests/FinanceStatementTests.cs (mới, 7 test), Fakes.cs, tests/Resource.UnitTests/Fakes.cs
  - docker-compose.override.yml: `reporting.api` thêm `ResourceClient__BaseAddress=http://resource.api:8080/`
- Change:
  - **Bảng `season_finance_statement`** (Reporting): một bản quyết toán/(parish, season): `money_in`, `purchase_cost`,
    `self_purchase_cost`, `parish_purchase_cost`, `net_amount`, `lines` (jsonb), `status` `DRAFT|PUBLISHED`,
    `published_at/by`, `xmin`. **Đã công bố là bất biến** (mọi sửa/công bố lại → 409 `FINANCE_STATEMENT_PUBLISHED`).
  - **Số liệu:** tiền quyên góp **đã thực nhận** (`rm_donation` MONEY) + chi thực tế của đơn mua (`rm_purchase_request`)
    + **tự mua** và **ban phụ trách mua kho tổng** lấy từ Resource qua `GET /internal/finance-totals` (API key).
    Resource không trả được → 503 `FINANCE_SOURCE_UNAVAILABLE`, không cho chốt số sai.
  - **Endpoint mới (Reporting):**
    `GET /api/v1/seasons/{id}/finance-statement` (PARISH/LEADER/MO — trả bản đã lưu, hoặc **preview** `isPreview=true`),
    `POST …/finance-statement` (PARISH — chốt số tạm, upsert draft),
    `POST …/finance-statement/publish` (PARISH — chốt lại số hiện tại rồi công bố),
    `GET …/finance-statement/public` (mọi role cùng giáo xứ — chỉ trả bản `PUBLISHED`, chưa có → 404).
  - **Endpoint nội bộ (Resource):** `GET /internal/finance-totals?parishId=&seasonId=` →
    `{ selfPurchaseTotal, parishPurchaseTotal }`, chỉ dùng `X-Internal-Api-Key`.
- Contract impact: **additive** — 4 operation mới ở Reporting + 1 internal ở Resource; không đổi shape cũ.
- Migration: **Có** (Reporting) — `F-RPT-07_SeasonFinanceStatement`, có `Down()`.
- Tests: Reporting **83/83** (thêm 7: preview, publish freeze + public, bất biến sau công bố, draft cập nhật,
  503 khi thiếu số liệu Resource, chưa công bố thì public 404, chỉ PARISH công bố); Resource **273/273**.
- Follow-up:
  - FE web: thẻ "Quyết toán chi thu mùa" trong `/community/finance` (chốt số + công bố) và trang chỉ đọc
    `/leader/finance`, `/material-officer/finance` (cùng đợt).
  - Báo cáo `reports/*` + export **chưa** có loại FINANCE (bản công bố đọc qua endpoint riêng); nếu cần xuất PDF/XLSX
    của bản công bố thì thêm `FINANCE` vào `ReportType` (dùng lại `lines`).

## 2026-12-01 (rev 10) — F-RES-23 thu hồi vật tư chưa dùng từ khu về kho tổng

- Branch: `feat/backend-workflow-improvements`
- Service: Resource
- Files:
  - `Resource.Domain/Inventory/ParishReturn.cs` (mới), `Resource.Domain/Inventory/MaterialTransaction.cs`
  - `Resource.Application/Inventory/ParishReturnContracts.cs`, `ParishReturnHandlers.cs` (mới),
    `Resource.Application/DependencyInjection.cs`
  - `Resource.Infrastructure/Inventory/ParishReturnStore.cs` (mới),
    `Data/Configurations/ParishReturnConfigurations.cs` (mới), `Data/ResourceDbContext.cs`, `DependencyInjection.cs`
  - `Resource.Api/Requests/ParishReturnRequests.cs`, `Endpoints/ParishReturnEndpoints.cs` (mới), `Endpoints/ResourceEndpoints.cs`
  - `Data/Migrations/*_F-RES-23_ParishReturn*.cs` (+ snapshot)
  - `tests/Resource.UnitTests/Inventory/ParishReturnTests.cs` (mới, 5 test), `tests/Resource.UnitTests/Fakes.cs`
- Change:
  - **Bảng `parish_return` + `parish_return_item`:** chiều ngược của phiếu phân xuống — vật tư chưa dùng của **một khu**
    trả về **kho tổng** trước khi chốt mùa. Trạng thái `IN_TRANSIT → RECEIVED | CANCELLED`.
  - **Endpoint mới:** `POST /api/v1/parish-returns` (MO của khu hoặc PARISH),
    `GET /api/v1/parish-returns`, `GET /{id}`, `POST /{id}/confirm-receipt` (PARISH),
    `POST /{id}/cancel` (PARISH/MO, lý do bắt buộc).
  - **Ghi sổ:** gửi phiếu → `TRANSFER_OUT` ở **sổ khu** (dưới stock lock khu + `StockGuard`: không vượt phần chưa
    phân bổ; phát `material.shortage.changed`); PARISH xác nhận → chỉ **số dùng được** post
    `DISTRIBUTION_RETURN` vào **sổ kho tổng** (phát `parish.material.stock.changed`); huỷ trước khi nhận
    → `TRANSFER_IN` trả hàng về khu.
  - `received_usable + received_unusable ≤ returned` (`422 PARISH_RETURN_RECEIPT_EXCEEDS_SENT`).
  - **Reference mới:** `TransactionReferenceType.PARISH_RETURN_ITEM` (mỗi dòng chỉ post một lần/loại nhờ unique index).
  - **Quyền đọc:** PARISH/ADMIN cả giáo xứ; LEADER/MO chỉ phiếu của khu mình (khu khác → 404).
- Contract impact: **additive** — 5 operation mới + 1 reference type; không đổi endpoint cũ.
- Migration: **Có** — `F-RES-23_ParishReturn` (2 bảng + 2 index + 1 CHECK), có `Down()`.
- Tests: `Resource.UnitTests` **273/273** (thêm 5 test: gửi phiếu rời sổ khu, xác nhận chỉ usable vào kho,
  nhận vượt số gửi bị chặn, huỷ hoàn hàng về khu, không vượt tồn chưa phân bổ).
- Follow-up:
  - FE web đã có `/material-officer/returns` + `/community/warehouse/returns` (cùng đợt).
  - Báo cáo FINANCE/`công bố chi thu` sẽ dùng dữ liệu phiếu trả + phiếu phân xuống để đối chiếu tồn khu ↔ kho tổng.

## 2026-12-01 (rev 9) — F-RES-22 kiểm kê vật tư cuối mùa (stocktake)

- Branch: `feat/backend-workflow-improvements`
- Service: Resource
- Files:
  - `Resource.Domain/Inventory/Stocktake.cs` (mới), `Resource.Domain/Inventory/MaterialTransaction.cs`,
    `Resource.Domain/Inventory/ParishMaterialTransaction.cs`
  - `Resource.Application/Inventory/StocktakeContracts.cs`, `StocktakeHandlers.cs` (mới),
    `Resource.Application/DependencyInjection.cs`
  - `Resource.Infrastructure/Inventory/StocktakeStore.cs` (mới),
    `Data/Configurations/StocktakeConfigurations.cs` (mới), `Data/Configurations/MaterialTransactionConfiguration.cs`,
    `Data/Configurations/ParishInventoryConfigurations.cs`, `Data/ResourceDbContext.cs`, `DependencyInjection.cs`
  - `Resource.Api/Requests/StocktakeRequests.cs`, `Endpoints/StocktakeEndpoints.cs` (mới), `Endpoints/ResourceEndpoints.cs`
  - `Data/Migrations/20261201153113_F-RES-22_Stocktake*.cs` (+ snapshot)
  - `tests/Resource.UnitTests/Inventory/StocktakeTests.cs` (mới, 8 test), `tests/Resource.UnitTests/Fakes.cs`
- Change:
  - **Bảng `stocktake` + `stocktake_item`:** một phiên kiểm kê cho **kho tổng** hoặc **một work area** của một mùa.
    Khi mở phiên, **số hệ thống được chụp** cho mọi vật tư đang có tồn (`system_quantity`); mỗi (vị trí, mùa)
    chỉ có 1 phiên `DRAFT|SUBMITTED` mở (`409 STOCKTAKE_ALREADY_OPEN`).
  - **Endpoint mới:** `POST /api/v1/stocktakes` (PARISH cho kho tổng; MO của khu hoặc PARISH cho khu),
    `GET /api/v1/stocktakes`, `GET /{id}`, `PATCH /{id}` (lưu số đếm, If-Match/xmin),
    `POST /{id}/submit`, `POST /{id}/approve` (PARISH), `POST /{id}/reject` (PARISH, lý do bắt buộc).
  - **Quy tắc:** mọi dòng phải được đếm mới gửi duyệt; dòng có chênh lệch hoặc có số hỏng/mất phải có lý do
    (`422 STOCKTAKE_VARIANCE_REASON_REQUIRED`); **người duyệt phải khác người đếm**
    (`409 STOCKTAKE_APPROVER_MUST_DIFFER`). Chỉ phiên `APPROVED` mới ghi sổ.
  - **Ghi sổ khi duyệt:** mỗi dòng lệch post **1** dòng ledger — thừa → `ADJUSTMENT_SURPLUS` (+), thiếu →
    `ADJUSTMENT_LOST` (−) — reference `STOCKTAKE_ITEM` + id dòng (unique index chống post lại). Kho khu dùng
    `material_transaction` (kèm `StockGuard` + stock lock khu, phát `material.shortage.changed`); kho tổng dùng
    `parish_material_transaction` (stock lock parish, phát `parish.material.stock.changed`).
  - **Enum/ledger:** thêm `TransactionType.ADJUSTMENT_SURPLUS` (inflow) và
    `TransactionReferenceType.STOCKTAKE_ITEM`; nới CHECK constraint dấu số lượng của **cả hai** ledger để nhận
    `ADJUSTMENT_SURPLUS > 0`.
  - **Quyền đọc:** PARISH/ADMIN cả giáo xứ; LEADER/MO chỉ phiên của khu mình phụ trách (khu khác → 404).
- Contract impact: **additive** — thêm 7 operation + 2 kiểu enum mới; không đổi shape endpoint cũ.
- Migration: **Có** — `20261201153113_F-RES-22_Stocktake` (2 bảng + 2 index + nới 2 CHECK constraint), có `Down()`.
- Tests: `Resource.UnitTests` **268/268** (thêm 8 test: snapshot kho tổng, thừa/thiếu, bắt buộc lý do,
  người duyệt ≠ người đếm, 1 phiên mở/vị trí, ghi sổ khu + phát shortage, reject, chặn xem phiên khu khác).
- Follow-up:
  - Reporting chưa có báo cáo "tồn cuối mùa vs opening mùa sau" (dữ liệu đã có trong `stocktake_item`);
    sẽ làm cùng báo cáo FINANCE ở bước "công bố chi thu".
  - FE web đã có trang `/community/stocktake` + `/material-officer/stocktake` (cùng đợt).
  - Volume: phiên bị giới hạn 500 vật tư/phiên (đủ cho một khu); nếu cần kiểm kê kho tổng lớn hơn thì tách theo nhóm vật tư.

## 2026-11-26 (rev 8) — proxy-upload nhận thêm PDF
- Branch: `feat/backend-workflow-improvements`
- Service: NotificationAudit
- Files: `NotificationAudit.Api/Controllers/FilesController.cs`
- Change: `PUT /api/v1/files/{fileId}/proxy-upload` thêm `application/pdf` vào `[Consumes]` (trước chỉ octet-stream/glb/png/jpeg/webp). Cần cho đường tải dự phòng khi presigned PUT thẳng lên R2 bị **CORS** chặn (bucket chưa có AllowedOrigins cho `http://localhost:5175`) — FE nay tự chuyển sang proxy-upload khi presigned PUT thất bại. File vẫn phải qua kiểm tra loại/kích thước theo purpose như cũ (`FileUploadOptions.AllowOtherPdf` mới cho PDF thật).
- Contract impact: Không đổi shape; chỉ mở thêm content type.
- Migration: Không.
- Tests: `dotnet build` 0 warning; `NotificationAudit.UnitTests` 164/164.
- Verify: `POST /files/upload-requests` (purpose `ReadinessEvidence`, PNG) → `PUT /api/v1/files/{id}/proxy-upload` → **200** (host presigned là `146b9d71….r2.cloudflarestorage.com`, đúng host bị CORS).
- Follow-up (hạ tầng): cấu hình CORS cho bucket R2 (`AllowedOrigins` = domain web + `http://localhost:5175`, `AllowedMethods` PUT/GET/HEAD, `AllowedHeaders` `content-type`) để đường presigned trực tiếp hoạt động trở lại; khi đó fallback proxy chỉ còn là lưới an toàn.

## 2026-11-26 (rev 7) — TNV được đọc điều kiện bắt đầu của nhiệm vụ mình nhận
- Branch: `feat/backend-workflow-improvements`
- Service: TaskExecution
- Files: `TaskExecution.Application/Tasks/TaskStartService.cs`, `TaskExecution.Api/Endpoints/TaskEndpoints.cs`, `tests/TaskExecution.UnitTests/Application/TaskStartTests.cs`, `tests/TaskExecution.UnitTests/Api/TaskRouteTests.cs`
- Change:
  - `GET /api/v1/tasks/{taskId}/start-eligibility` nay cho cả **VOLUNTEER** (trước chỉ LEADER). Trong service, `LoadEligibilityScopeAsync` cho phép:
    - trưởng khu (LEADER + đúng `LeaderUserId`) như cũ, hoặc
    - **người có assignment** trên task (PENDING/ACCEPTED/IN_PROGRESS/COMPLETED) đọc điều kiện (advisory).
    Các role khác và người không có assignment vẫn nhận 403 `WORK_AREA_ACCESS_DENIED`.
  - `POST /tasks/{taskId}/start` **vẫn chỉ LEADER** (không đổi).
  - Lý do: app mobile (dành cho TNV) gọi endpoint này để hiển thị cảnh báo trước khi vào ca; trước đây luôn 403 nên app hiểu là "chưa xác minh được điều kiện" và **khoá nút Bắt đầu việc** dù việc đã đủ người/đủ vật tư.
- Contract impact: Không đổi shape response. Thay đổi quyền: VOLUNTEER có assignment đọc được `start-eligibility` (200 thay vì 403).
- Migration: Không.
- Tests: TaskExecution **408/408** (thêm `Assigned_volunteer_reads_the_start_conditions_but_cannot_start_the_task`; route test nay kỳ vọng `Leader, Volunteer`; test HTTP dùng MO cho ca bị chặn và thêm ca VOLUNTEER đọc 200 / start 403).
- Verify E2E (docker): TNV `dinh.truong@…` (trưởng nhóm nhiệm vụ, ACCEPTED) gọi `start-eligibility` → **200** (`acceptedMembers 2/2`, `materialsKnown true`); trước khi sửa là 403.
- Follow-up: web leader nay có nút **Bắt đầu làm** (`POST /tasks/{id}/start`) — trước đây web chỉ có `ready` nên việc không chuyển sang IN_PROGRESS.

## 2026-11-26 (rev 6) — kỹ năng khai báo thiếu cấp bậc không còn bị coi là "0 điểm"
- Branch: `feat/backend-workflow-improvements`
- Service: TaskExecution, Identity
- Files:
  - `TaskExecution.Application/Users/IIdentityUserLookup.cs` (`VolunteerSkills.DefaultLevel`, `Meets`)
  - `Identity.Domain/Entities/SkillLevels.cs` (`Default = "BASIC"`)
  - `Identity.Domain/Entities/AppUser.cs` (`ReplaceSkills`, `ReplaceSkillLevels`)
  - `tests/TaskExecution.UnitTests/Application/VolunteerSkillTests.cs`, `.../VolunteerMatchTests.cs`
  - `tests/Identity.UnitTests/Domain/AppUserS2Tests.cs`
- Change:
  - **`VolunteerSkills.Meets`:** kỹ năng đã khai báo nhưng `skill_level = null` được tính là **BASIC** (yêu cầu INTERMEDIATE/ADVANCED/EXPERT vẫn bị loại). Trước đây `SkillLevels.Meets(null, "BASIC")` = `0 >= 1` = false, nên TNV khai báo đúng kỹ năng vẫn bị:
    - `409 TASK_SKILL_MISMATCH` khi đăng ký nhiệm vụ (`AssignmentService.EnsureSkills`),
    - biến mất khỏi `GET /tasks/{id}/volunteer-matches` (danh sách mời phân công rỗng),
    - không chọn được làm trưởng nhóm (`TaskTeamLeaderEligibility`).
  - **Identity ghi cấp bậc mặc định:** `AppUser.ReplaceSkills` tạo link mới với `SkillLevels.Default` (BASIC) thay vì null; `ReplaceSkillLevels` chuẩn hoá `null → BASIC`. Nguyên nhân gốc là client (mobile) gọi `PUT /users/me/skills` chỉ với `{ skillIds }` → mọi kỹ năng mới đều `skill_level = null`. API shape không đổi (vẫn nhận cả `skillIds` và `skills`).
- Contract impact: Không đổi shape. Hành vi: response `GET /internal/users` và `GET /users/me` có thể trả `skillLevel: "BASIC"` cho kỹ năng trước đây là `null`; matching coi null = BASIC.
- Migration: Không (cột `skill_level` vẫn nullable; dữ liệu cũ null vẫn hoạt động nhờ quy tắc mới).
- Tests: `TaskExecution.UnitTests` **407/407**, `Identity.UnitTests` **165/165** (thêm `A_declared_skill_without_a_level_counts_as_basic`, `A_volunteer_with_an_unlevelled_skill_still_matches_a_basic_requirement`, `A_newly_declared_skill_defaults_to_basic_and_a_null_level_is_not_stored`).
- Verify E2E (docker, mùa `Giáng sinh 2026`): `GET /tasks/89d0da89-0154-43fa-8f0a-29ecdee2382d/volunteer-matches` → 3 ứng viên (trước: 0); `POST /tasks/{id}/applications` bằng TNV `khanh.dang@…` → **201** (trước: 409 `TASK_SKILL_MISMATCH`).
- Follow-up: mobile đã gửi kèm `skills: [{skillId, skillLevel}]` khi lưu hồ sơ; dữ liệu demo (`SeedingData`) đã bổ sung cấp bậc cho các TNV liên quan hang đá.

## 2026-11-26 (rev 5) — seeder demo không còn tự thêm dữ liệu vào DB đã seed
- Branch: `feat/backend-workflow-improvements`
- Service: ParishCoordination
- Files: `ParishCoordination.Infrastructure/Data/ParishCoordinationDataSeeder.cs`
- Change: `ParishCoordinationDataSeeder` chỉ tạo dữ liệu demo khi **bảng `parish` còn rỗng**. Trước đây nó kiểm tra theo id cố định nên sau khi nạp dữ liệu demo thật (`SeedingData`, mùa 2025) mỗi lần restart service lại thêm `GrottoWorks Demo Parish` + `Demo Season 2026` + `Demo Work Area North` → rác trong màn hình demo (mùa 2026 xuất hiện lại, khu vực thứ 4).
- Contract impact: Không.
- Migration: Không.
- Verify: `docker compose down -v && build && up -d` → `npm run seed:2025:demo` (mùa 2025 + 3 khu) → restart parish → `work_area_scope`=3, `parish`=2, `work_area`=3; API qua gateway: 1 mùa 2025 COMPLETED, 3 khu READY, 4 task COMPLETED; `GET /parish-inventory/purchases` + `GET /dashboards/season` OK.
- Follow-up: seeder các service khác (Identity/Readiness/…) có thể vẫn seed khi bảng rỗng — nếu cần demo sạch hoàn toàn thì nên áp dụng cùng nguyên tắc "chỉ seed khi DB rỗng".

## 2026-11-26 (rev 4) — merge `main` + clone copies the map pin
- Branch: `feat/backend-workflow-improvements`
- Service: ParishCoordination
- Files: `ParishCoordination.Application/Seasons/Commands/CloneSeason/CloneSeasonCommand.cs`
- Change: `CloneSeason` now copies **`MapX/MapY`** (ghim khu trên sơ đồ) sang khu vực của mùa mới, cùng với `Latitude/Longitude`. Trước đó FE phải ghim lại từng khu sau khi clone (localStorage) — giờ BE clone nguyên tử.
- Contract impact: Không đổi shape. `WorkAreaDto.mapX/mapY` + `mapX/mapY` trong POST/PATCH work-area là tính năng của `main` (migration `20261126040000_AddWorkAreaMapPin`).
- Migration: Không (dùng migration của `main`).
- Tests: `dotnet build GrottoWorks_BE.slnx` 0 warning; toàn bộ unit test xanh — Resource 260, ParishCoordination 334, TaskExecution 405, Identity 164, NotificationAudit 164, Reporting 76, Readiness 52, Platform 12.
- Follow-up (FE đã làm cùng đợt): ghim đọc/ghi qua `WorkArea.mapX/mapY` thay cho localStorage; màn ADMIN bỏ gọi `/dashboards/season` (endpoint nay chỉ cho PARISH); hiển thị thông báo khi lưu sơ đồ trả 503 `FILE_ATTACHMENT_PENDING`.

## 2026-11-26 (rev 3) — parish buys, no cost estimate, area material estimate
- Branch: `feat/backend-workflow-improvements`
- Service: Resource
- Files: `Resource.Domain/Inventory/ParishPurchaseReceipt.cs` (new), `Resource.Domain/Inventory/MaterialTransaction.cs` (`TransactionReferenceType.ParishPurchaseItem`), `Resource.Infrastructure/Data/Configurations/ParishPurchaseConfigurations.cs` (new), `Resource.Infrastructure/Data/ResourceDbContext.cs`, `Resource.Infrastructure/Inventory/ParishPurchaseStore.cs` (new), `Resource.Infrastructure/Inventory/InventoryStore.cs`, `Resource.Infrastructure/DependencyInjection.cs`, `Resource.Application/Inventory/IParishPurchaseStore.cs` (new), `Resource.Application/Inventory/ParishPurchaseHandlers.cs` (new), `Resource.Application/Requirements/RequirementHandlers.cs`, `Resource.Application/DependencyInjection.cs`, `Resource.Api/Requests/ParishPurchaseRequests.cs` (new), `Resource.Api/Endpoints/ParishWarehouseEndpoints.cs`, `Resource.Api/Endpoints/RequirementEndpoints.cs`, `Data/Migrations/20261126150936_ParishPurchaseReceipts*.cs` (+ snapshot), `tests/Resource.UnitTests/Inventory/ParishPurchaseTests.cs` (new), `tests/Resource.UnitTests/Requirements/RequirementTests.cs`, `tests/Resource.UnitTests/Fakes.cs`.
- Change:
  - **Ban phụ trách nhập vật tư đã mua (có hoá đơn):** `POST /api/v1/parish-inventory/purchases` (PARISH, 201) + `GET /api/v1/parish-inventory/purchases?seasonId=&limit=` (PARISH/ADMIN). Body: `seasonId`, `buyerName` (bắt buộc), `supplierName`, `purchaseDate`, `items[{materialId, quantity, unitPrice}]`, `invoices[{id}]` (**bắt buộc**), `note`. Tổng tiền tính ở server, mỗi dòng post `PURCHASE_DELIVERY` vào **ledger kho tổng** (reference `PARISH_PURCHASE_ITEM`), phát `ParishMaterialStockChanged` để các màn khác thấy tồn mới → sau đó phân bổ xuống khu vực.
  - **Ước lượng vật tư của khu vực được bật lại:** `POST /work-areas/{id}/material-requirements` và `PATCH /material-requirements/{id}` trả về nghiệp vụ thật (bỏ `MANUAL_MATERIAL_REQUIREMENT_DISABLED`). Người ghi: **MO của khu** (khi mùa chưa archived) hoặc **PARISH/ADMIN khi mùa còn `PLANNING`** (`WORK_AREA_SCOPE_DENIED` nếu khác). Vật tư phải ACTIVE, mỗi (khu, vật tư) 1 dòng (`REQUIREMENT_EXISTS`), PATCH có optimistic version.
  - **"Cần" = max(ước lượng khu, tổng vật tư task):** `IInventoryStore.GetRequiredTotalsAsync` gộp `material_requirement` (ACTIVE) với `task_material_plan` theo từng (khu, vật tư) và lấy **max** → ước lượng có tác dụng khi chưa có task, task khai nhiều hơn thì theo task, không đếm trùng.
  - **Bỏ ước tính chi phí khỏi yêu cầu bổ sung:** BE giữ cột `estimated_cost` (nullable) để tương thích, nhưng client đã ngừng gửi → `EstimatedTotal = 0`, BR-32 (duyệt vượt dự toán) không còn kích hoạt vì không có dự toán.
- Contract impact: Additive 2 endpoint (`parish-inventory/purchases` GET/POST). `material-requirements` POST/PATCH đổi từ luôn 422 sang nghiệp vụ thật (thay đổi hành vi, không đổi shape).
- Migration: Yes — `20261126150936_ParishPurchaseReceipts` (`parish_purchase_receipt`, `parish_purchase_item`, unique `ux_parish_purchase_item_material`, index theo parish/season/ngày). Apply trước khi start Resource.
- Tests: `dotnet test tests/Resource.UnitTests` → **260/260 pass** (thêm `ParishPurchaseTests`, viết lại `RequirementTests`, `MigrationSnapshotTests` xác nhận snapshot khớp model).
- Follow-up: dashboard/báo cáo tài chính nên cộng thêm "vật tư Ban phụ trách đã mua" (hiện chỉ có self-purchase); FE web đã có dialog nhập + danh sách gần đây ở `/community/warehouse`.

## 2026-11-26
- Branch: `feat/backend-workflow-improvements`
- Service: Resource, TaskExecution, ApiGateway
- Files: `Resource.Domain/Purchases/SelfPurchaseReceipt.cs`, `Resource.Infrastructure/Data/Configurations/SelfPurchaseConfigurations.cs`, `Resource.Application/Inventory/SelfPurchaseHandlers.cs`, `Resource.Api/Requests/EmergencyPurchaseRequests.cs` (new), `Resource.Api/Endpoints/SelfPurchaseEndpoints.cs`, `Resource.Application/DependencyInjection.cs`, `Data/Migrations/20261126142831_EmergencyPurchaseFields.cs` (+ designer + snapshot), `TaskExecution.Application/Assignments/AssignmentService.cs`, `Resource.Application/Purchases/PurchaseHandlers.cs`, `ApiGateway/YarpApiGateway/appsettings.json`, `tests/Resource.UnitTests/Purchases/PurchaseTests.cs`, `tests/Resource.UnitTests/Inventory/SelfPurchaseTests.cs` (new), `tests/Resource.UnitTests/Fakes.cs` (`FakeSelfPurchaseStore`), `tests/TaskExecution.UnitTests/Application/AssignmentTestFixture.cs` (parish buyer), `tests/TaskExecution.UnitTests/Application/TaskRecruitmentTests.cs`, `tests/TaskExecution.UnitTests/Application/AttendanceReviewTests.cs`.
- Change:
  - **Mua khẩn cấp của TNV trong lúc làm việc:** new `POST /api/v1/tasks/{taskId}/emergency-purchases` (VOLUNTEER, 201). The volunteer must be an assignee of the task (`EMERGENCY_PURCHASE_NOT_ASSIGNEE`), the task must be `IN_PROGRESS` (`TASK_INVALID_STATE`), the invoice file(s) are mandatory, and the draft total must be **under 500,000 VND** (`EMERGENCY_PURCHASE_LIMIT`). The receipt is stored with `source = VOLUNTEER_EMERGENCY` and `task_id`, posts the same `PURCHASE_DELIVERY` ledger rows as MO self-purchases and publishes shortage signals.
  - **`self_purchase_receipt` gains `task_id` (nullable, indexed) and `source` (`MO_SELF_PURCHASE` | `VOLUNTEER_EMERGENCY`)** so finance/reporting can separate the two origins; the domain rejects any other source (`SELF_PURCHASE_SOURCE_INVALID`).
  - **Việc đi mua trở lại do Ban phụ trách đảm nhận:** a `PURCHASE` task assignee must be a PARISH user again (`EnsureActiveAsync(..., Parish)`) and the purchase buyer must be PARISH (`PURCHASE_BUYER_NOT_PARISH`) — volunteers no longer receive purchase tasks; large shortages stay MO → supplementary supply request → PARISH.
- Contract impact: Additive endpoint + 2 additive fields on the self-purchase receipt DTO (`taskId`, `source`). `POST /purchase-requests/{id}/purchases` reverts to parish-only buyer (restores the documented rule from before `075ea73`).
- Migration: Yes — `20261126142831_EmergencyPurchaseFields` (`task_id`, `source` default `MO_SELF_PURCHASE`, index `ix_self_purchase_task`). Apply before starting Resource.
- Tests: `SelfPurchaseTests` covers assignee-only, task must be in progress, < 500,000 VND (boundary), mandatory invoice, unknown material and the happy path (ledger + `VOLUNTEER_EMERGENCY`). `TaskRecruitmentTests`/`AttendanceReviewTests` now assert a purchase task cannot be offered to a volunteer (`USER_ROLE_MISMATCH`); the old "first purchase check-in starts the task" case was removed with the volunteer purchase flow. Resource 246 → 251 passing, TaskExecution 405 passing (Docker `dotnet test`).
- Follow-up: FE/mobile read the new `source` field when listing self-purchases (mobile now shows an emergency-purchase screen in the task detail); Reporting still needs an aggregate for volunteer emergency purchases.

## 2026-11-26
- Branch: `feat/backend-workflow-improvements`
- Service: ParishCoordination, Resource
- Files: `ParishCoordination.Application/Seasons/Commands/CloneSeason/CloneSeasonCommand.cs` (new), `ParishCoordination.Api/Requests/CloneSeasonRequest.cs` (new), `ParishCoordination.Api/Endpoints/SeasonEndpoints.cs`, `ParishCoordination.Application/DependencyInjection.cs`, `Resource.Application/Purchases/PurchaseRequestHandlers.cs`, `docs/BE-CHANGELOG.md`.
- Change:
  - **`POST /api/v1/seasons/{sourceSeasonId}/clone`** (ADMIN/PARISH, 1 transaction): creates a PLANNING season and copies the selected work areas with name, description, category, coordinates, optionally dates shifted by the season window (`SAME_DAY_OF_SEASON`) and leader/MO/community (`copyAssignments`). Returns `{ season, areas, warnings }` so the FE can seed its cache and copy its map pins by area id. New season status is always PLANNING and readiness/checklist is not copied.
  - **Supplementary-supply requests only for real shortages**: `PurchaseShortageGuard` now rejects any line whose material has no shortage in the work area (`PURCHASE_NO_SHORTAGE`) — the manual override cannot bypass the rule.
- Contract impact: Additive endpoint `POST /seasons/{id}/clone` (shape already specified in `GrottoWorks_FE/docs/specs/2026-11-03-clone-season-and-parish-map.md`). `createPurchaseRequest` now enforces an existing business rule (no new fields).
- Migration: No.
- Follow-up: FE clone dialog copies map pins client-side right after the response; when map pins become server-side (`work_area.map_x/map_y`) the clone handler should copy them in the same transaction.

## 2026-11-26
- Branch: `feat/backend-workflow-improvements`
- Service: Resource, TaskExecution, ApiGateway
- Files: `Resource.Domain/Purchases/SelfPurchaseReceipt.cs` (new), `Resource.Infrastructure/Data/Configurations/SelfPurchaseConfigurations.cs` (new), `Resource.Infrastructure/Inventory/SelfPurchaseStore.cs` (new), `Resource.Application/Inventory/ISelfPurchaseStore.cs` + `SelfPurchaseHandlers.cs` (new), `Resource.Api/Requests/SelfPurchaseRequests.cs` + `Endpoints/SelfPurchaseEndpoints.cs` (new), `Resource.Domain/Inventory/MaterialTransaction.cs`, `Resource.Domain/Purchases/Purchase.cs`, `Resource.Infrastructure/Data/ResourceDbContext.cs`, DI + `ResourceEndpoints.cs`, `Data/Migrations/20261126131758_SelfPurchaseReceipts.cs` (+ snapshot), `TaskExecution.Application/Users/IIdentityUserLookup.cs`, `TaskExecution.Application/Assignments/AssignmentService.cs`, `Resource.Application/Purchases/PurchaseHandlers.cs`, `ApiGateway/YarpApiGateway/appsettings.json`, unit tests (`PurchaseTests`, `ShortageTests`, `DonationTests`).
- Change:
  - **Vật tư người khác tự mua (ngoài luồng purchase request):** new tables `self_purchase_receipt` + `self_purchase_item`; MO of the work area records buyer name, supplier, date, lines and **mandatory invoice photos**; each line posts a `PURCHASE_DELIVERY` ledger row referenced by `SELF_PURCHASE_ITEM` so stock and cost stay linked (`POST /api/v1/work-areas/{workAreaId}/self-purchases`, `GET /api/v1/self-purchases`).
  - **Mua trong lúc thực hiện task:** a `PURCHASE` task may again be carried by a VOLUNTEER as well as a PARISH user (`EnsureActiveAnyAsync`, `TaskScopeAccess.GetWorkAreaForAssigneeWriteAsync`, buyer resolution accepts both roles).
  - **Chứng từ bắt buộc:** `Purchase.ConfirmDelivery` now rejects a delivery with no receipt file (`PURCHASE_RECEIPT_REQUIRED`).
- Contract impact: Additive (2 new endpoints + new tables). `confirmPurchaseDelivery` now enforces an existing documented rule; buy-task assignment accepts VOLUNTEER again (additive for callers).
- Migration: Yes — `20261126131758_SelfPurchaseReceipts` (2 tables, 4 indexes).
- Tests: Resource 246 pass, TaskExecution 405 pass (via `mcr.microsoft.com/dotnet/sdk:10.0` container). Two stale tests updated: manual requirement handlers are disabled (shortage test now drives the aggregate) and BR-37 material-donation-without-area now requires PARISH.
- Follow-up: Apply the migration, rebuild/restart Resource + TaskExecution + gateway, extend Reporting read models with self-purchase lines (finance report currently sums via the list API), and update `docs/api-contract-parish-warehouse.md` when the contract is published.

## 2026-11-26
- Branch: `feat/backend-workflow-improvements`
- Service: Identity, Reporting, Resource, TaskExecution, NotificationAudit, ApiGateway
- Files: `Services/Identity/*`, `Services/Reporting/*`, `Services/Resource/*`, `Services/TaskExecution/*`, `Services/NotificationAudit/*`, `ApiGateway/YarpApiGateway/appsettings.json`, unit tests, and parish warehouse docs
- Change: Completed pending workflow and reporting improvements, added parish warehouse inventory/distribution APIs and read models, expanded identity scope handling, and aligned purchase/donation/task notification behavior.
- Contract impact: Additive parish warehouse endpoints and scope/read-model data; existing contracts remain backward-compatible.
- Migration: Yes. Reporting and Resource database snapshots/migrations add parish warehouse and read-model structures.
- Follow-up: Build and run unit tests, apply reporting/resource migrations, restart affected services, then verify warehouse, purchase, donation, and notification flows through the API gateway.

## 2026-11-26
- Branch: `main`
- Service: ParishCoordination, NotificationAudit
- Files: `Services/ParishCoordination/ParishCoordination.Domain/Entities/Parish.cs`, `ParishCoordination.Application/Parishes/*`, `ParishCoordination.Infrastructure/Data/Configurations/ParishConfiguration.cs`, `ParishCoordination.Infrastructure/Data/Migrations/20261126020000_AddParishMapImage.cs`, `ParishCoordination.Infrastructure/Files/ParishFileAttachmentClient.cs`, `ParishCoordination.Api/Endpoints/ParishEndpoints.cs`, `Services/NotificationAudit/NotificationAudit.Application/Files/FileUpload.cs`, `NotificationAudit.Application/Files/FileAttachmentHandler.cs`, `GrottoWorks_FE/src/features/map/api.ts`
- Change: Made parish map metadata server-backed per parish, added MapImage attachment/finalization against the parish record, and allowed same-parish/ADMIN download of attached map images.
- Contract impact: Additive `GET/PUT /api/v1/parishes/{parishId}/map`; existing parish DTO gains optional `mapImageFileId` and `mapImageFileName` fields.
- Migration: Yes. Adds `map_image_file_id` and `map_image_file_name` to `parish`.
- Follow-up: Build/restart ParishCoordination and NotificationAudit, re-upload the map, and verify the parish account can resolve the download URL. Existing pending upload records can be cleaned after migration.

## 2026-11-26
- Branch: `main`
- Service: NotificationAudit, ApiGateway
- Files: `Services/NotificationAudit/NotificationAudit.Application/DependencyInjection.cs`, `NotificationAudit.Application/Files/FileUpload.cs`, `NotificationAudit.Infrastructure/Files/S3FileObjectStorage.cs`, `NotificationAudit.Api/Controllers/FilesController.cs`, `NotificationAudit.Api/Endpoints/NotificationAuditEndpoints.cs`, `NotificationAudit.Api/Program.cs`
- Change: Added same-origin server-side R2 proxy upload flow for MapImage/DesignAsset; browser no longer performs direct presigned PUT, and pending objects are uploaded, copied, inspected, and completed through NotificationAudit.
- Contract impact: Additive `PUT /api/v1/files/{fileId}/proxy-upload`; existing presigned upload contract remains available.
- Migration: No.
- Follow-up: Retain R2 CORS for direct client flows still used elsewhere until those flows are migrated; remove failed pending upload records/objects through cleanup jobs.

## 2026-11-26
- Branch: `main`
- Service: ApiGateway, NotificationAudit, frontend map
- Files: `ApiGateway/YarpApiGateway/appsettings.Development.json`, `docker-compose.override.yml`, `docs/ops/cloudflare-r2.md`, `GrottoWorks_FE/src/features/map/pages/ParishMapPage.tsx`, locale files
- Change: Added 5175 local origins to gateway/MinIO/R2 CORS documentation and moved the hidden file input outside embedded-header mode so the admin map upload button opens the file picker.
- Contract impact: None.
- Migration: No.
- Follow-up: Apply both 5175 origins to the Cloudflare R2 bucket CORS policy, then re-test direct browser upload.

## 2026-11-26
- Branch: `main`
- Service: Reporting, NotificationAudit/Frontend map handling
- Files: `Services/Reporting/Reporting.Api/Endpoints/ReportEndpoints.cs`, `Services/Reporting/Reporting.Application/Reports/DashboardHandlers.cs`, `GrottoWorks_FE/src/features/dashboards/api.ts`, `GrottoWorks_FE/src/features/dashboards/ParishOverview.tsx`, `GrottoWorks_FE/src/features/map/localStore.ts`, `GrottoWorks_FE/src/features/map/pages/ParishMapPage.tsx`, `GrottoWorks_FE/src/features/areas/pages/AreaFormDialog.tsx`
- Change: Added ADMIN access and explicit parish scope to season dashboards; stopped legacy/non-GUID map keys from calling the file download endpoint and added orphan map cleanup.
- Contract impact: Additive dashboard query parameter `parishId`; season dashboard now accepts ADMIN and PARISH. No existing request shape is removed.
- Migration: No.
- Follow-up: Restart Reporting and frontend dev server, then re-login and verify the 403/404 logs disappear.

## 2026-11-26
- Branch: `main`
- Service: ApiGateway, NotificationAudit, local object storage
- Files: `ApiGateway/YarpApiGateway/appsettings.Development.json`, `docker-compose.override.yml`, `docs/ops/cloudflare-r2.md`
- Change: Added `http://127.0.0.1:5173` to local gateway and MinIO CORS origins, and documented the same origin for Cloudflare R2 bucket CORS.
- Contract impact: None; local browser-origin configuration only.
- Migration: No.
- Follow-up: Apply the R2 CORS policy in the Cloudflare dashboard and verify a direct browser upload.

## 2026-11-26
- Branch: `main`
- Service: NotificationAudit
- Files: `Services/NotificationAudit/NotificationAudit.Contracts/Files/FileContracts.cs`, `Services/NotificationAudit/NotificationAudit.Domain/Files/FileObject.cs`, `Services/NotificationAudit/NotificationAudit.Application/Files/FileUpload.cs`
- Change: Added `MapImage` and `DesignAsset` upload purposes for Cloudflare R2, with purpose-specific MIME/size validation.
- Contract impact: Additive enum values `MAP_IMAGE`, `DESIGN_ASSET`; existing upload contract unchanged.
- Migration: No.
- Follow-up: Configure R2 CORS on the bucket and rotate the supplied R2 API token into a secret before production.

## 2026-11-26
- Branch: `main`
- Service: Resource
- Files: `Services/Resource/Resource.Infrastructure/Requirements/MaterialRequirementStore.cs`, `Services/Resource/Resource.Infrastructure/Inventory/InventoryStore.cs`, `Services/Resource/Resource.Application/Requirements/RequirementHandlers.cs`, `tests/Resource.UnitTests/Requirements/RequirementTests.cs`
- Change: Task material plans now derive work-area material requirements and shortage totals; manual create/update requirement handlers are disabled.
- Contract impact: Additive enforcement: manual POST/PATCH requirement writes return `MANUAL_MATERIAL_REQUIREMENT_DISABLED` (422); GET requirement/shortage values now aggregate real task materials.
- Migration: No.
- Follow-up: Rebuild and restart Resource API/gateway; ensure task material change events have been consumed into `task_material_plan` before validating shortages.

## 2026-11-26
- Branch: `main`
- Service: Resource
- Files: `Services/Resource/Resource.Domain/Inventory/ParishMaterialTransaction.cs`
- Change: Qualify the `Inventory.Quantity` helper to avoid collision with the entity's `Quantity` property and unblock Resource API compilation.
- Contract impact: None.
- Migration: No.
- Follow-up: Rebuild and restart `resource.api` and `yarpapigateway` so parish warehouse routes are available in local development.