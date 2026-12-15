# Resource Service

Internal Support reconciliation uses `GET /internal/support-transfers?ids=...` and `GET /internal/work-areas/{id}/available-materials?materialIds=...` (1–100 UUIDs, API-key protected, not routed through Gateway/OpenAPI). Transfers include immutable identity/approval and receipt facts plus local tenant/season scope; unknown IDs are omitted. Availability subtracts allocations from confirmed ledger stock in one database query and clamps to zero. It is advisory: the existing transfer command rechecks under its stock lock. Neither query mutates stock or reads TaskExecution's database.

Support receipt confirmation now commits the receipt state, TRANSFER_IN ledger and outbox/shortage facts in one local transaction. Transfer-out shortage facts are also staged before the stock lease commits. Both source and target must be writable. A dependency failure cannot leave a committed receipt without its corresponding event intent; actual publisher delivery remains asynchronous.

Purchase-request submit/approve/reject now wrap business saves, state history and integration-outbox writes in the same PostgreSQL transaction. The existing publisher writes through the same scoped ResourceDbContext; failure before commit rolls back all three. This does not claim that every other Resource producer has already been audited for atomicity.

Vật tư, tồn kho, mua sắm, quyên góp, đồ mượn (owner: Vũ — spec §5.2, tag `Materials`, `Purchases`, `Contributions`).
Trạng thái: F-RES-01 (một phần), 02, 03, 04, 05 — S2/S3; F-RES-06, 07 — S4; F-RES-09, 10, 11 — S5/S6; F-RES-12, 13 — S5; F-RES-13b, 13c, 15, 16 — S6; F-RES-17, 18, 20 — S7; F-RES-14 — S8.

## Kiến trúc

`GET /internal/materials?ids={id}&ids={id}` supplies catalog references to TaskExecution. The API requires the internal API key, is hidden from OpenAPI and has no Gateway route. It accepts 1–100 non-empty IDs, deduplicates them and omits unknown IDs; inactive entries are returned with `INACTIVE` so callers can reject new usage. It does not expose stock or accept catalog writes.

### Scope replication qua RabbitMQ

Khi `TaskEvents:Enabled=true`, Resource nhận `PlanningScopeSnapshot` tại queue `resource-planning-scopes` và `TaskScopeSnapshot` tại queue `resource-task-snapshots`. Task snapshot chứa scope cha nên có thể tạo projection còn thiếu. Inbox và các thay đổi projection được commit cùng transaction; advisory lock theo Season phối hợp hai queue. Snapshot cũ không ghi đè source version mới. Không lấy trạng thái Season từ snapshot con để ghi đè projection Season hiện tại.

Các producer mới vẫn chưa được bật tự động. Backfill/reconciliation và cutover HTTP sẽ được thực hiện sau khi các phía nhận đã sẵn sàng. Consumer business event cũ tiếp tục tồn tại; snapshot kỹ thuật không thay thế integration event nghiệp vụ.

`resource-task-materials` consumes `task.materials.changed` into `task_material_plan`/`task_material_plan_item`. Complete Task snapshots also restore this replica in the same inbox transaction as parent/task projections. Legacy snapshots with no material field preserve the current plan; an explicit empty array clears it at the new source version. Replay/stale messages cannot restore an older plan. These tables are Resource-owned projections; TaskExecution still owns `task_material`. Consumption does not rewrite the Leader's manual `material_requirement`, inventory ledger or allocation history.

```
Services/Resource/
├── Resource.Domain/          # Catalog, Scope (projection), Inventory (requirement, ledger, InventoryCalculator), Purchases
├── Resource.Contracts/       # Event contract-first: material.shortage.changed, purchase.request.submitted/decided
├── Resource.Application/     # Handler thường (không MediatR), WorkAreaAccess, InventoryReader, ShortageTracker
├── Resource.Infrastructure/  # EF Core + Npgsql (resource_db), store, migration
└── Resource.Api/             # Minimal API + BuildingBlocks.Web/Security
tests/Resource.UnitTests/     # xUnit + FluentAssertions, fake store (không cần DB)
```

- Dùng chung `BuildingBlocks.Web` (envelope, ProblemDetails, correlation id) và `BuildingBlocks.Security` (JWT, `ICurrentUser`)
  như ParishCoordination. Domain không phụ thuộc ASP.NET: ném `DomainRuleException(code, kind)`,
  `DomainRuleTranslationMiddleware` đổi sang `DomainException` của BuildingBlocks (Validation → 422, Conflict → 409,
  NotFound → 404, Forbidden → 403, BadRequest → 400, PreconditionFailed → 412).
- Enum JSON và cột trạng thái đều `SNAKE_CASE_UPPER` (`IN_PROGRESS`, `OPENING_STOCK`).
- Query list: tham số lạ, `size > 100`, sort/enum sai → 400 (`QueryReader`).

## Chạy local

`dotnet run --project Services/Resource/Resource.Api` (port 5183) với `ConnectionStrings:ResourceDatabase`,
`Jwt:SigningKey`, `InternalApi:ApiKey`; migrate tự động lúc startup. Docker: `resource.api` port 6103.
Mẫu request: `Resource.Api.http`.

## Endpoint

| Endpoint | operationId | Quyền | Function |
|---|---|---|---|
| `GET /api/v1/material-categories` | `listMaterialCategories` | USER (mặc định ACTIVE) | F-RES-02 |
| `POST /api/v1/material-categories` | `createMaterialCategory` | MO | F-RES-02 |
| `PATCH /api/v1/material-categories/{id}` | `updateMaterialCategory` | MO | F-RES-02 |
| `GET /api/v1/materials` | `listMaterials` | USER (`categoryId,status,q`, sort `name|code`) | F-RES-02 |
| `POST /api/v1/materials` | `createMaterial` | MO | F-RES-02 |
| `PATCH /api/v1/materials/{id}` | `updateMaterial` | MO (unit khóa khi đã có số lượng) | F-RES-02 |
| `GET /api/v1/work-areas/{id}/material-requirements` | `listMaterialRequirements` | USER cùng parish | F-RES-03 |
| `POST /api/v1/work-areas/{id}/material-requirements` | `createMaterialRequirement` | MO của work area | F-RES-03 |
| `PATCH /api/v1/material-requirements/{id}` | `updateMaterialRequirement` | MO của work area; `version`/`If-Match` | F-RES-03 |
| `POST /api/v1/inventory/opening-stock` | `recordOpeningStock` | MO của work area; 1 lần/(work area, material) | F-RES-04 |
| `GET /api/v1/inventory` | `listInventory` | PARISH, LEADER, MO (`seasonId,workAreaId,materialId,onlyShortage`) | F-RES-04 |
| `GET /api/v1/materials/{id}/allocation-history` | `getAllocationHistory` | PARISH, LEADER, MO (`from,to,workAreaId`) | F-RES-04 |
| `POST /api/v1/parish-inventory/opening-stock` | `recordParishOpeningStock` | PARISH; 1 lần/(parish, season, material) | F-RES-21 |
| `GET /api/v1/parish-inventory` | `listParishInventory` | PARISH; ADMIN kèm `parishId` (`seasonId,materialId`) | F-RES-21 |
| `GET /api/v1/parish-inventory/history` | `getParishMaterialHistory` | PARISH; ADMIN kèm `parishId` (`seasonId,materialId,from,to`) | F-RES-21 |
| `POST /api/v1/parish-inventory-adjustments` | `createParishInventoryAdjustment` | PARISH — `DAMAGED|LOST|DISPOSED`, lý do bắt buộc, ≤ tồn kho tổng | F-RES-21 |
| `POST /api/v1/parish-distributions` | `createParishDistribution` | PARISH — xuất kho tổng → `IN_TRANSIT` | F-RES-21 |
| `GET /api/v1/parish-distributions` | `listParishDistributions` | PARISH, LEADER, MO (scope khu), ADMIN — `seasonId,workAreaId,status` | F-RES-21 |
| `POST /api/v1/parish-distributions/{id}/confirm-receipt` | `confirmParishDistributionReceipt` | MO của khu đích — usable → `TRANSFER_IN` | F-RES-21 |
| `POST /api/v1/parish-distributions/{id}/cancel` | `cancelParishDistribution` | PARISH — chỉ `IN_TRANSIT`, hoàn `DISTRIBUTION_RETURN` | F-RES-21 |
| `GET /api/v1/parish-donors` | `listParishDonors` | PARISH — danh sách donor parish mình (`q,page,size`) cho picker khi ghi quyên góp vào kho tổng; tạo/sửa donor vẫn thuộc MO | F-RES-21 |
| `GET /api/v1/work-areas/{id}/shortages` | `getWorkAreaShortages` | PARISH, LEADER, MO | F-RES-05 |
| `GET /api/v1/seasons/{id}/material-needs` | `listMaterialNeeds` | USER cùng parish (chỉ shortage > 0) | F-RES-05 |
| `GET /api/v1/purchase-requests` | `listPurchaseRequests` | PARISH, LEADER, MO (`seasonId,workAreaId,status`, sort `createdAt`, mặc định mới nhất trước) | F-RES-06 |
| `POST /api/v1/purchase-requests` | `createPurchaseRequest` | MO của work area → PLANNING | F-RES-06 |
| `GET /api/v1/purchase-requests/{id}` | `getPurchaseRequest` | PARISH, LEADER, MO cùng parish; VOLUNTEER là người mua — kèm `purchases` | F-RES-06 |
| `PATCH /api/v1/purchase-requests/{id}` | `updatePurchaseRequest` | MO của work area; chỉ PLANNING; `items` thay toàn bộ dòng; `version`/`If-Match` | F-RES-06 |
| `POST /api/v1/purchase-requests/{id}/submit` | `submitPurchaseRequest` | MO của work area: PLANNING → PENDING_APPROVAL | F-RES-06 |
| `POST /api/v1/purchase-requests/{id}/approve` | `approvePurchaseRequest` | **PARISH** cùng giáo xứ (BR-29 đổi 26/11/2026) | F-RES-07 |
| `POST /api/v1/purchase-requests/{id}/reject` | `rejectPurchaseRequest` | **PARISH**; `reason` bắt buộc (BR-31) | F-RES-07 |
| `GET /api/v1/purchase-requests/{id}/history` | `getPurchaseRequestHistory` | PARISH, LEADER, MO — `StateChange[]` cũ → mới | F-RES-06 |
| `GET /api/v1/donors` | `listDonors` | MO (parish mình), ADMIN (`parishId` tùy chọn) — `q` (tên/sđt/email), `linked`, sort `name|createdAt` | F-RES-12 |
| `POST /api/v1/donors` | `createDonor` | MO, ADMIN (ADMIN bắt buộc `parishId`); `userId` tùy chọn | F-RES-12 |
| `PATCH /api/v1/donors/{id}` | `updateDonor` | MO, ADMIN; tên + liên hệ; `version`/`If-Match` | F-RES-12 |
| `GET /api/v1/donations` | `listDonations` | PARISH, LEADER, MO — `seasonId,workAreaId,donorId,type,status`, mới nhất trước | F-RES-13 |
| `POST /api/v1/donations` | `recordDirectDonation` | MO: MATERIAL → work area nhận; MONEY → MO của work area (nếu có) hoặc MO của season. **PARISH**: MATERIAL không work area → kho tổng | F-RES-13 |
| `GET /api/v1/donations/{id}` | `getDonation` | MO cùng parish; VOLUNTEER chỉ donation của donor gắn với tài khoản mình | F-RES-13 |
| `GET /api/v1/users/me/contributions` | `listMyContributions` | VOLUNTEER — donation của donor gắn với tài khoản (`seasonId`) | F-RES-13 |
| `GET /api/v1/seasons/{id}/contribution-needs` | `listContributionNeeds` | USER cùng parish — shortage trừ phần đã pledge chưa giao | F-RES-13b |
| `POST /api/v1/donations/material-pledges` | `pledgeMaterialDonation` | VOLUNTEER — vật tư work area đang có requirement | F-RES-13b |
| `POST /api/v1/donations/monetary-pledges` | `pledgeMonetarySupport` | VOLUNTEER — tiền cho season (work area tùy chọn) | F-RES-13b |
| `POST /api/v1/donations/{id}/cancel` | `cancelDonationPledge` | VOLUNTEER chủ pledge, MO của work area/season; `reason` bắt buộc | F-RES-13b |
| `POST /api/v1/donations/{id}/receipts` | `recordDonationReceipt` | MO của work area/season — một lần nhận thực tế của pledge | F-RES-13c |
| `POST /api/v1/material-allocations` | `allocateMaterial` | MO của work area — từ phần chưa phân bổ, tùy chọn gắn task đang mở | F-RES-15 |
| `GET /api/v1/material-allocations` | `listMaterialAllocations` | PARISH, LEADER, MO — `seasonId,workAreaId,taskId,materialId` | F-RES-15 |
| `POST /api/v1/inventory-adjustments` | `createInventoryAdjustment` | MO của work area — `DAMAGED|LOST|DISPOSED`, lý do bắt buộc, ≤ phần chưa phân bổ | F-RES-16 |
| `POST /api/v1/tasks/{id}/material-reports` | `submitTaskMaterialReport` | Task COMPLETED: VOLUNTEER được giao task (assignee ACCEPTED). Task CANCELLED còn allocation: assignee hoặc MO của work area | F-RES-17 |
| `GET /api/v1/tasks/{id}/material-reports` | `listTaskMaterialReports` | LEADER, MO cùng parish; VOLUNTEER được giao task | F-RES-17 |
| `POST /api/v1/task-material-reports/{id}/verify` | `verifyTaskMaterialReport` | MO của work area — trả phần remaining về kho | F-RES-17 |
| `POST /api/v1/task-material-reports/{id}/request-revision` | `requestMaterialReportRevision` | MO của work area — lý do bắt buộc | F-RES-17 |
| `POST /api/v1/support-response-materials/{itemId}/confirm-receipt` | `confirmSupportMaterialReceipt` | MO của work area nhận — `TRANSFER_IN` phần usable | F-RES-20 |
| `POST /api/v1/loan-offers` | `offerItemForLoan` | VOLUNTEER — nhập giùm người cho mượn (D-05) | F-RES-18 |
| `GET /api/v1/loan-offers` | `listLoanOffers` | MO — `status` (mặc định OFFERED) | F-RES-18 |
| `POST /api/v1/loan-offers/{id}/accept` · `/reject` | `acceptLoanOffer` · `rejectLoanOffer` | MO của work area / season; reject cần lý do | F-RES-18 |
| `GET /api/v1/borrowed-items` | `listBorrowedItems` | PARISH, LEADER, MO — `seasonId,workAreaId,status,overdue` | F-RES-18 |
| `GET /api/v1/borrowed-items/overdue` | `listOverdueBorrowedItems` | MO — `date`, `withinDays` (mặc định 2) | F-RES-18 |
| `POST /api/v1/borrowed-items/{id}/issue` · `PUT …/assignment` · `POST …/return` · `POST …/incidents` | `issueBorrowedItem` · `assignBorrowedItem` · `returnBorrowedItem` · `recordBorrowedItemIncident` | MO | F-RES-18 |
| `PATCH /api/v1/donations/{id}` | `adjustDonation` | MO của work area/season — sửa một receipt, lý do bắt buộc, đối soát kho | F-RES-14 |
| ~~`POST /api/v1/purchase-requests/{id}/purchases`~~ | ~~`recordPurchase`~~ | **Gỡ 06/12/2026** — yêu cầu bổ sung không gắn tiền; Ban phụ trách mua qua `POST /api/v1/parish-inventory/purchases` | F-RES-09 |
| ~~`POST /api/v1/purchases/{id}/receipts`~~ · `~~/confirm-delivery`~~ · `~~/request-info`~~ · `~~/approve-cost-overrun`~~ | — | **Gỡ 06/12/2026** (cùng lý do trên); handler/domain còn trong code nhưng không còn route | F-RES-09/10/11 |
| `PUT /internal/work-area-scopes/{id}` | — | Service (`X-Internal-Api-Key`) — feed tạm | F-RES-01 |
| `PUT /internal/season-scopes/{id}` | — | Service (`X-Internal-Api-Key`) — feed tạm | F-RES-01 |
| `PUT /internal/task-scopes/{id}` | — | Service (`X-Internal-Api-Key`) — feed tạm `task_projection` (work area, type, status, assignee ACCEPTED) | F-RES-01 |
| `POST /internal/support-transfers` | — | TaskExecution (`X-Internal-Api-Key`) — `TRANSFER_OUT`, idempotent theo `supportResponseMaterialId` (BuildingBlocks README §5.4) | F-RES-20 |

## Quy tắc tồn kho (BA 8.5, Contract 7.1)

- Mọi thay đổi stock chỉ qua `material_transaction` (append-only, theo work area — BR-23/24). Dấu cố định theo loại
  (nhập > 0, xuất < 0) ở Domain **và** CHECK trong DB. Mọi phát sinh trừ `OPENING_STOCK` phải có `reference_type/id`;
  unique `(reference_type, reference_id, transaction_type)` → mỗi chứng từ chỉ post một lần.
- `InventoryCalculator`: `confirmedAvailable = SUM(ledger)`, `unallocated = available − allocated` (allocated = tổng
  `material_allocation_item`, Contract 7.1; phần dư sau task quay lại qua `TASK_RETURN` khi MO verify — F-RES-17),
  `shortage = max(0, required − (available − TASK_RETURN))` (BR-25). Phần trả về từ task là hàng đã nhận một lần: nó
  tăng `unallocated` nhưng không đáp ứng requirement lần nữa (allocation không bao giờ giảm — BR-51). `existing_quantity`
  của requirement chỉ để hiển thị.
- Command nào lưu thay đổi rồi publish event phải chạy trong `IUnitOfWork` (một transaction, dùng chung transaction đang
  mở) để thay đổi và dòng outbox commit cùng nhau.
- `material.shortage.changed` (v1) chỉ phát khi shortage của (work area, material) thực sự đổi.

## Kho tổng giáo xứ (F-RES-21, quyết định 26/11/2026, thay C-05)

Giáo xứ giữ **một kho tổng theo mùa**; MO chỉ quản lý vật tư đã được phân xuống khu của mình. Kho tổng có ledger
riêng `parish_material_transaction` (không dùng `work_area_id` nullable trên `material_transaction`) để MO không bao
giờ chạm được tồn kho tổng — kể cả qua lỗi truy vấn.

- `parish_material_transaction`: append-only, `(parish_id, season_id, material_id)`, dấu cố định theo loại, CHECK trong
  DB. Loại: `OPENING_STOCK` (1 lần/(parish, season, material)), `PURCHASE_DELIVERY`, `DONATION_IN`,
  `DISTRIBUTION_OUT` (−), `DISTRIBUTION_RETURN` (+), `INVENTORY_ADJUSTMENT` (−). Mọi loại trừ `OPENING_STOCK` phải có
  `reference_type/reference_id`.
- `parish_distribution` + `parish_distribution_item`: phiếu phân xuống **2 bước** — PARISH lập phiếu (post
  `DISTRIBUTION_OUT` ở kho tổng, `status = IN_TRANSIT`) → MO của khu đích xác nhận (`TRANSFER_IN` usable vào ledger khu,
  unusable chỉ ghi nhận) hoặc PARISH huỷ khi còn `IN_TRANSIT` (`DISTRIBUTION_RETURN`). `origin` = `MANUAL` hoặc
  `PURCHASE` (tự tạo khi MO xác nhận giao hàng mua).
- `SeasonScope.ParishId` (backfill từ `work_area_scope`) cho phép kiểm tra "cùng giáo xứ" khi ghi kho tổng.
- Quyền: PARISH ghi/đọc; LEADER và MO đọc phiếu phân xuống trong scope của mình; ADMIN chỉ đọc (phải nêu `parishId`).
- Event: `parish.material.stock.changed` (Reporting — chưa có consumer, xem "Việc còn mở"), `parish.distribution.issued`
  (báo MO khu đích), `parish.distribution.received` (báo người lập phiếu).
- Hợp đồng chi tiết: `docs/api-contract-parish-warehouse.md`.

## Purchase request (F-RES-06/07, BA 8.6 + 9.5, D-01)

- `PLANNING` → `PENDING_APPROVAL` (submit) → `APPROVED` / `REJECTED` (**PARISH** cùng giáo xứ, đổi 26/11/2026). Không có DRAFT (R-12,
  Contract v1.3.2). Chỉ sửa khi PLANNING; PLANNING được
  phép chưa có dòng/lý do, submit thì bắt buộc ≥ 1 dòng + lý do (BR-27). Phê duyệt áp dụng cho cả request.
- Dòng: material ACTIVE, mỗi material 1 lần/request, `requestedQuantity > 0` (2 số lẻ), `estimatedCost` = chi phí cả dòng
  (VND, ≥ 0, null = chưa ước tính). `estimatedTotal` = tổng các dòng, trả về dạng `Money { amount, currency: "VND" }`.
- **Chặn vượt shortage** (BA 8.6 "không tạo khi shortage = 0 trừ override + lý do"): mỗi dòng ≤ `shortage − phần đã xin ở
  request mở khác` (PENDING_APPROVAL, APPROVED, BUYER_ASSIGNED, PURCHASED) của cùng work area; vượt → 409
  `PURCHASE_EXCEEDS_SHORTAGE` trừ khi dòng có `shortageOverrideReason`. Kiểm tra lúc tạo/sửa dòng **và** lại lúc submit.
- Event: `purchase.request.submitted` (kèm `leaderUserId` để báo Leader), `purchase.request.decided` (`decision` =
  `APPROVED|REJECTED`, `decidedByUserId`, `note`) — Task (F-TSK-17) chỉ cho tạo task PURCHASE khi APPROVED.
  Payload: `Resource.Contracts/Events/PurchaseRequest*.cs`, cần Lâm review (plan §4.2 "giữa S4 chốt với Lâm").
- ~~Mua và nhận hàng (F-RES-09/10/11)~~: **đã gỡ 06/12/2026.** Yêu cầu bổ sung chỉ là yêu cầu — không gắn tiền.
  Ban phụ trách mua trực tiếp cho kho tổng (`POST /api/v1/parish-inventory/purchases`) rồi phát hành phiếu phân
  xuống khu (`SUPPLEMENT`, gắn `purchaseRequestId`); người khác tự mua thì đi luồng hoàn tiền `self-purchases`.
  Domain/handler `Purchase` vẫn còn để đọc dữ liệu cũ nhưng **không còn route**.
- BR-32: `costOverrun` = chi phí purchase > dự toán còn lại (tổng `estimatedCost` − chi phí các purchase đã CONFIRMED);
  khi đó cần **PARISH** `approveCostOverrun` trước khi MO xác nhận (đổi 26/11/2026). Request không có dự toán → không chặn.
- Hóa đơn: `receipt_file_ids` (≤ 5) lưu tạm id file — chờ F-NTF-01 kiểm tra quyền sở hữu/trạng thái file (BR-69).
  `requestPurchaseInfo` → NEEDS_INFO (lý do ở `info_request_reason`), người mua gửi thêm hóa đơn → SUBMITTED.
- Bổ sung so với ERD v3.6 (đã ghi ở spec §3): bảng kỹ thuật `purchase_request_state_change` (nguồn của
  `getPurchaseRequestHistory`) và cột `purchase_request_item.shortage_override_reason`.

## Donor (F-RES-12)

- Không bao giờ tự gộp donor theo tên/sđt/email (ERD note) — trùng tên vẫn tạo bản ghi mới; MO tự chọn donor có sẵn.
- `userId` (tùy chọn, unique) liên kết tài khoản volunteer: kiểm tra qua Identity `GET /internal/users` (cùng cách
  ParishCoordination, config `IdentityClient:BaseAddress` + `InternalApi:ApiKey`) — không tồn tại → 422
  `DONOR_USER_NOT_FOUND`, khác parish → 422 `DONOR_USER_OTHER_PARISH`, đã liên kết → 409 `DONOR_USER_ALREADY_LINKED`,
  Identity lỗi → 503 `IDENTITY_UNAVAILABLE`. Liên kết chỉ đặt lúc tạo (PATCH chỉ sửa tên + liên hệ).
- **Bổ sung so với ERD**: cột `donor.parish_id` — ERD không có, nhưng thiếu nó thì MO parish này đọc được sđt/email donor
  parish khác. MO chỉ thấy/sửa donor parish mình (khác → 404), ADMIN thấy tất cả.

## Donation ghi nhận trực tiếp (F-RES-13, BA 8.7, BR-35..39)

- Tạo donation `RECEIVED` + **một** `donation_receipt` trong cùng transaction. MONEY: `amount > 0`, không có item (BR-36),
  `workAreaId` tùy chọn (không có thì bắt buộc `seasonId`). MATERIAL: bắt buộc `workAreaId` + ≥ 1 item (BR-37) — **trừ
  PARISH**: `workAreaId = null` nghĩa là quyên góp vào **kho tổng** của giáo xứ (bắt buộc `seasonId`) và post vào
  `parish_material_transaction` `DONATION_IN`; mỗi material 1 lần, `receivedQuantity > 0`,
  `0 ≤ unusableQuantity ≤ receivedQuantity`. `receivedAt` mặc định là lúc ghi, không được ở tương lai (cho lệch 5 phút).
- Tồn kho: mỗi dòng receipt có usable > 0 ghi 1 `material_transaction` `DONATION_RECEIPT` vào work area nhận (hoặc 1
  `parish_material_transaction` `DONATION_IN` nếu PARISH chọn kho tổng),
  `reference = (DONATION_RECEIPT_ITEM, id dòng receipt)` → unique index ledger đảm bảo chỉ post **một lần** (BR-38). Phần
  unusable không vào kho. Donation, receipt và ledger lưu trong **một** `SaveChanges` (một transaction).
- Trạng thái item suy ra từ số lượng: `FULLY_RECEIVED`, `UNUSABLE` (nhận nhưng không dùng được hết)…
- Event: `contribution.receipt.confirmed` cho **mọi** receipt (`isDirect`, `isFirstReceipt`, `donorUserId` null với donor
  ngoài — không có điểm) + `material.shortage.changed` khi shortage đổi. Payload: `Resource.Contracts/Events/ContributionReceiptConfirmed.cs`.
- `listMyContributions`: Contract chưa có schema `Contribution` → tạm trả `Donation` của donor gắn với tài khoản.

## Pledge (F-RES-13b, D-02, BA 8.7)

- Pledge đầu tiên tự tạo donor gắn tài khoản volunteer (tên lấy từ Identity; Identity lỗi → tên tạm "Tình nguyện viên",
  MO sửa sau), các pledge sau dùng lại. Donation `PLEDGED`, **không** đụng kho hay tiền đã nhận (BR-39).
- MATERIAL: chỉ vật tư work area đang có requirement ACTIVE (422 `PLEDGE_MATERIAL_NOT_REQUIRED`), `pledgedQuantity > 0`.
  MONEY: `amount > 0`, season bắt buộc, work area tùy chọn.
- `listContributionNeeds`: `remainingNeed = max(0, shortage − pledgedOutstanding)` để volunteer không pledge trùng.
  Nhu cầu tiền cần ngân sách season (ParishCoordination) → chưa liệt kê.
- Sửa donation (F-RES-14): sửa số liệu **một receipt** (`receiptId` + dòng mới hoặc `receivedAmount`), lý do bắt buộc.
  Chênh lệch usable: tăng → `DONATION_RECEIPT`, giảm → `ADJUSTMENT_DISPOSED` (chỉ trong phần chưa phân bổ, có lock),
  `reference = (INVENTORY_ADJUSTMENT, id lần sửa)`, lý do ở note. Tổng/trạng thái donation tính lại. Event
  `contribution.donation.adjusted` (delta + lý do) để Reporting sửa contribution.
- Lần nhận (F-RES-13c, BR-38): MONEY → `receivedAmount`; MATERIAL → `items[{donationItemId, receivedQuantity,
  unusableQuantity}]`. Cộng dồn received/unusable/amount; PLEDGED → PARTIALLY_RECEIVED → RECEIVED khi đủ; nhận vượt
  cam kết vẫn ghi và trả `warnings`. Phần usable của mỗi dòng post kho đúng một lần như donation trực tiếp. Donation
  RECEIVED/CANCELLED không nhận thêm (409). Response: receipt + `donationStatus` + `warnings`.
- Hủy: chỉ PLEDGED / PARTIALLY_RECEIVED, lý do 1–500 ký tự; receipt đã nhận giữ nguyên. Event `contribution.pledged`
  (kèm `materialOfficerUserId` để báo MO).

## Allocation (F-RES-15, BR-33, BR-34)

- Cấp từ phần **chưa phân bổ** của đúng work area (BR-24); thiếu → 409 `MATERIAL_INSUFFICIENT_AVAILABLE`. Tùy chọn
  gắn task (phải có trong `task_projection`, cùng work area, chưa COMPLETED/CANCELLED). Không đổi ledger hay shortage.
- Đồng thời: lệnh xuất kho của một work area chạy trong transaction có `pg_advisory_xact_lock` theo work area
  (`IWorkAreaStockLock`) → hai MO lấy phần cuối thì chỉ một thành công (BA edge case 19; smoke: 6 request song song → 1×201,
  5×409). Dùng lại cho chuyển kho (F-RES-20) và điều chỉnh tồn (F-RES-16).
- `allocated_quantity` là lịch sử, không sửa/xóa (BR-34); Contract chưa có endpoint hủy allocation.
- Điều chỉnh tồn (F-RES-16): ghi `ADJUSTMENT_DAMAGED/LOST/DISPOSED` âm, `reference = (INVENTORY_ADJUSTMENT, id riêng)` vì
  ERD không có bảng adjustment; lý do lưu ở `transaction_note`. Không bao giờ cộng lại usable (BR-43). Chỉ trừ được phần
  chưa phân bổ (vật tư đã cấp cho task báo hỏng/mất qua material report — F-RES-17).

## Task material report (F-RES-17, BR-44..51)

- Task `COMPLETED` (BR-44): chỉ volunteer có assignee ACCEPTED (`task_projection.assignee_user_ids`).
- Task `CANCELLED` còn vật tư đã cấp (V-04): assignee **hoặc MO của work area** nộp report (task hủy trước khi có người
  nhận thì không có assignee); MO verify như thường và phần remaining đã verify quay về kho. Khi `task.status.changed`
  chuyển task sang CANCELLED mà task còn allocation, Resource phát một lần `material.allocation.recall-required`
  (taskId, work area, MO, các dòng allocation) để NotificationAudit nhắc MO thu hồi.
- Allocation cấp cho work area (không gắn task) được xem là **đã tiêu thụ** khi cấp, không có đường trả về kho (V-05);
  muốn thu hồi phần dư thì cấp theo task.
- Mỗi
  allocation item của task đúng **một** dòng, không thêm material khác (BR-45); `remaining + damaged + lost ≤ allocated`.
- Một report/task (unique `task_id`); `REVISION_REQUIRED` → volunteer gửi lại vào chính report đó (thay dòng).
- Verify (MO của work area, BR-47): nhập `verified_*` cho mọi dòng; `verifiedRemaining > 0` → `TASK_RETURN` vào **đúng**
  work area, `reference = (TASK_MATERIAL_REPORT_ITEM, id dòng)` → post một lần (BR-49). Damaged/lost không vào kho (BR-50).
  Allocation giữ nguyên (BR-51); `usedQuantity = allocated − remaining − damaged − lost`. Một transaction.
- Event `material-report.submitted` (kèm MO cần verify), `material-report.verified`, `material.allocation.recall-required`.
- **Bổ sung so với ERD**: cột `task_material_report.revision_reason` (lý do trả về cho volunteer xem).

## Chuyển kho hỗ trợ vật tư (F-RES-20, D-03, BR-63/64, R-08/22/23)

- Task duyệt → gọi đồng bộ `POST /internal/support-transfers`: dưới lock tồn kho work area **nguồn**, số lượng ≤ phần
  chưa phân bổ (BR-63) → `TRANSFER_OUT`. Idempotent theo `supportResponseMaterialId` (smoke: 5 lần gọi song song y hệt →
  1×201, 4×200, đúng 1 dòng ledger). Hai work area phải khác nhau, cùng season.
- Bảng kỹ thuật `support_transfer` (khóa = `support_response_material_id` của Task) giữ trạng thái `IN_TRANSIT → RECEIVED`
  và số đã gửi để MO bên nhận xác nhận đúng; `support_response_material` vẫn thuộc TaskExecution.
- Một MO bên nhận xác nhận (R-23): `usable + unusable ≤ đã gửi`, chỉ usable → `TRANSFER_IN` (BR-64). Cả hai dòng ledger
  `reference = (SUPPORT_RESPONSE_MATERIAL, itemId)` → mỗi loại post một lần. Event `support.transfer.confirmed`.

## Đồ mượn (F-RES-18, D-05, BR-41..43)

- Volunteer nhập loan offer (tên + liên hệ người cho mượn, ngày trả dự kiến bắt buộc — BR-41) và là đầu mối liên hệ;
  event `loan.offer.submitted` báo MO. OFFERED → ACCEPTED/REJECTED (lý do) → ISSUED → IN_USE (work area/task cùng season)
  → RETURNED với tình trạng GOOD/DAMAGED/LOST (BR-42). OVERDUE suy ra từ `expected_return_date` (giờ Việt Nam).
- Đồ mượn **không** thuộc catalog và **không** vào ledger. `borrow_transaction`: dòng ISSUE (đóng lại khi trả, ghi tình
  trạng + số lượng trả) và dòng INCIDENT (DAMAGED/LOST khi đang mượn, không có ngày trả).
- Job nhắc (`BorrowedItemReminderService`, mỗi `BorrowedItems:ReminderIntervalMinutes` = 60): hạn hôm nay/mai →
  `borrowed-item.return-due`, quá hạn → `borrowed-item.overdue`, mỗi item tối đa 1 lần/ngày (`last_reminded_on`).
  Tắt bằng `BorrowedItems:RemindersEnabled=false`.
- **Bổ sung so với ERD**: cột `borrowed_item.rejection_reason`, `borrowed_item.last_reminded_on`.

## Phạm vi (scope)

- Đọc: mọi user cùng parish (parish khác → 404). Ghi: MO được gán cho work area; duyệt purchase request: Leader được gán
  cho work area (403 `WORK_AREA_SCOPE_DENIED`).
  Season `ARCHIVED` → 409 `SEASON_READ_ONLY` (BR-07).
- Scope lấy từ projection `work_area_scope` (spec §2.2). **Tạm thời** nạp qua `/internal/*-scopes` vì Parish chưa
  publish `planning.work-area.*` / `planning.season.*`; consumer MassTransit sau này gọi đúng các handler
  `ApplyWorkAreaSnapshotHandler` / `ApplySeasonStatusHandler` (payload cần có: xem BuildingBlocks README §5.2).

## File hóa đơn (F-NTF-01)

Hóa đơn của `recordPurchase` / `attachPurchaseReceipt` phải là file đã upload xong, purpose `PURCHASE_RECEIPT`, do chính
buyer upload — kiểm tra qua NotificationAudit `GET /internal/files/{id}` (`NotificationAuditClient:BaseAddress`); lỗi như
Readiness (422 `FILE_*`, 503 `FILE_SERVICE_UNAVAILABLE`). Không cấu hình địa chỉ → bỏ qua kiểm tra.

## Event từ TaskExecution

`TaskIntegrationEvent` qua RabbitMQ (`TaskEvents:Enabled`) hoặc `POST /internal/task-events`: `task.status.changed`,
`task.assignment.responded` (ACCEPTED) cập nhật `task_projection` của task đã project (BuildingBlocks README §5.6).
Feed scope của Parish (`/internal/season-scopes`, `/internal/work-area-scopes`) nhận đúng body Parish đang gửi (không cần
`seasonStatus`, có projection `season_scope`).

## Outbox (event ra ngoài)

Event (bảng "Event" ở trên) ghi vào `integration_event_outbox`, `OutboxDispatcher` đẩy lên RabbitMQ dưới dạng
`ResourceIntegrationEvent` (BuildingBlocks README §5.7). Broker chết → event nằm chờ, tự gửi lại khi broker sống.

## Việc còn mở

- Consumer `planning.*`, `task.status.changed`, `task.materials.changed`, `task.completion.reviewed`,
  `task.purchase-task.assigned` (F-RES-01 phần còn lại; `task_projection` đã có, đang nạp qua `/internal/task-scopes`) — chờ Lâm publish event và outbox của F-PLT-05.
- Event đang chỉ log (`LoggingIntegrationEventPublisher`) — chưa qua outbox.
- Purchase request: chưa có endpoint hủy (Contract chưa có; BA cho PLANNING/PENDING/APPROVED → CANCELLED).
- `recordPurchase` cần `Idempotency-Key` (F-PLT-07); file hóa đơn chờ F-NTF-01.
- `recordDirectDonation` cần `Idempotency-Key` (Contract 4.1) nhưng `IdempotencyFilter` (F-PLT-07, Lâm) chưa có → client
  retry có thể ghi trùng donation. Bằng chứng ảnh (`evidenceFileIds`) chờ F-NTF-01.
- Gateway: `/purchase-requests/{id}/purchase-tasks` đã **bỏ** 02/12/2026 (leader khu không còn tạo nhiệm vụ đi mua).
- Chưa có integration test tự động (Testcontainers); đã smoke E2E trên PostgreSQL 16 + gateway.
- **Kho tổng (26/11/2026)**: Reporting đã consume `parish.material.stock.changed` → `rm_parish_material_line` + dòng
  "Kho tổng giáo xứ" trong báo cáo vật tư; NotificationAudit đã map `parish.distribution.issued/received` và báo ban
  hành giáo khi có `purchase.request.submitted`.
- **Gán user PARISH vào task PURCHASE**: đã mở trong TaskExecution (`assignVolunteer` + accept/decline cho task PURCHASE);
  `recordPurchase` ưu tiên assignee PARISH, fallback user PARISH đã duyệt request.
- Không có job dọn phiếu phân xuống `IN_TRANSIT` quá hạn (hiện PARISH tự huỷ).
- Chưa build/test được trên máy này: chỉ có .NET SDK 9.0.300 trong khi solution target `net10.0` (cài SDK bị từ chối).


## Community warehouses

`community_id` on `parish_material_transaction`, `parish_distribution`, and `parish_return` identifies the warehouse. Null always means the parish warehouse; existing records remain null. Opening-stock and source-reference uniqueness are enforced separately for parish and community ledgers. Stock locks include the nullable community scope. Parish stocktakes, purchases, donations, and Reporting stock events continue to use null scope.

COMMUNITY may write only its claimed community in its parish. PARISH may read a selected community using `communityId`, validated against the parish's replicated work-area snapshots; a community without a local work-area snapshot is unavailable to PARISH until that snapshot arrives. PARISH cannot write community stock. A distribution target must belong to the issuing community, parish, and season. There are no interwarehouse transfers.

| Method | Route | Access |
| --- | --- | --- |
| GET | `/api/v1/community-inventory` | COMMUNITY; PARISH selects `communityId` |
| GET | `/api/v1/community-inventory/history` | COMMUNITY; PARISH selects `communityId` |
| POST | `/api/v1/community-inventory/opening-stock` | COMMUNITY |
| POST | `/api/v1/community-inventory/receipts` | COMMUNITY; physical receipt only, no purchase or finance record |
| POST | `/api/v1/community-inventory-adjustments` | COMMUNITY |
| GET/POST | `/api/v1/community-distributions` | read: COMMUNITY/PARISH/assigned MO; create: COMMUNITY |
| GET | `/api/v1/community-distributions/{id}` | COMMUNITY/PARISH/assigned MO |
| POST | `/api/v1/community-distributions/{id}/cancel` | COMMUNITY |
| POST | `/api/v1/community-distributions/{id}/confirm-receipt` | assigned MO |
| GET/POST | `/api/v1/community-returns` | read: COMMUNITY/PARISH/assigned MO; send: assigned MO |
| GET | `/api/v1/community-returns/{id}` | COMMUNITY/PARISH/assigned MO |
| POST | `/api/v1/community-returns/{id}/cancel` | assigned MO |
| POST | `/api/v1/community-returns/{id}/confirm-receipt` | COMMUNITY |

Inventory queries require `seasonId`; history also requires `materialId`. Request bodies and receipt/version rules follow the existing parish warehouse APIs. Return creation captures the source work area's community; confirmation uses that persisted warehouse even if the area is reassigned later. Only usable receipt quantities enter stock. Distribution issue and return operations retain transactions, stock locks, and optimistic concurrency.

System exports explicitly include community ownership and return headers/items. Community balance changes do not publish parish-only stock projection events. Gateway routes must cover `community-inventory`, `community-inventory-adjustments`, `community-distributions`, and `community-returns`.

Migration `CommunityWarehouseScope` is additive and includes a frozen model snapshot and Down. Down refuses to remove scope while community records exist, preventing silent conversion into parish stock. No database migration was applied during implementation.
