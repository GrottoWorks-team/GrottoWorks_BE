# ParishCoordination integration

`planning.work-area.assigned` preserves the Work Area snapshot and adds `communityChanged`, `leaderChanged`, and `materialOfficerChanged`. Flags compare original and current assignments inside the business transaction. A Community change does not imply either role holder was reassigned; consumers must not infer changes from current role IDs. Technical scope snapshots remain unchanged.

Planning scope delivery uses RabbitMQ permanently. The legacy `TaskScopeSync` HTTP module and rollback switches are removed.

`PlanningEvents:DispatchEnabled` defaults to false. When enabled, business events and technical planning snapshots use the transactional planning outbox. A reconciliation worker scans existing Seasons, then Work Areas, at startup and every 30 minutes (`PlanningEvents:ReconcileIntervalMinutes`, 1–1440). Keyset batches of 100 use repeatable-read transactions and the same advisory lock as the dispatcher.

Published technical snapshots are requeued at the same source version with the original event ID/envelope; pending rows retain retry backoff. Reconciliation does not replay business events or increment domain versions. Each child snapshot embeds its parent Season. Consumers must retain their inbox and monotonic-version checks. Configure the broker and enable `PlanningEvents:DispatchEnabled` for delivery; there is no HTTP scope fallback.

The forward `RemoveTaskScopeHttpOutbox` migration drops the retired HTTP outbox only after this database has published planning scope snapshots for every current Season and Work Area version. If the guard fails, run reconciliation and drain the planning outbox using the preceding broker-enabled release, then retry. Historical migrations retain their frozen outbox schema. Rolling the migration back restores only the empty retired table, not its delivery history.


## WorkArea unit ownership

COMMUNITY callers read and manage only areas owned by their token community. Creation uses that community when omitted and rejects a different community or a missing token community. PARISH callers read their entire parish and create/manage only parish-owned areas (`CommunityId = null`). ADMIN retains access across parishes; assigned LEADER users retain area update and scene editing rights. Parish isolation applies before unit checks. Scene snapshots, scene history, progress, and paginated area totals follow the same community read scope.

LEADER and MO assignments require an active Identity user with the expected role, the same parish, and exactly the area's CommunityId (including null for parish personnel). Identity lookup reads CommunityId additively. COMMUNITY cannot manage season lifecycle.

Ownership reassignment through `PUT /api/v1/work-areas/{workAreaId}/community` is ADMIN-only. Actual changes fail closed with HTTP 503 `WORK_AREA_TRANSFER_SAFETY_UNAVAILABLE` until task and material dependency safety checks are available. No ownership, leader, MO, or historical assignments are automatically cleared. Planning-state and version preconditions still apply; unchanged ownership is idempotent.

`GET /internal/users/{userId}/work-area-responsibilities` is hidden from OpenAPI and protected by the existing `X-Internal-Api-Key` filter. It returns the standard envelope with `data: { "hasResponsibilities": true|false }`. The query checks whether the user is assigned as LEADER or MO on any WorkArea, including historical areas, so Identity can prevent unsafe unit transfers. An empty user ID returns 400. This query reads only ParishCoordination's own database.


Identity directory lookups use hidden, internal-key-authenticated routes:
- `GET /internal/parishes/{parishId}` returns `data: { "id": "..." }`.
- `GET /internal/communities/{communityId}` returns `data: { "id": "...", "parishId": "...", "status": "ACTIVE|INACTIVE" }`.

Both use the standard success envelope, return 404 for missing records and 400 for empty GUIDs, and require `X-Internal-Api-Key`. Community lookup returns the stored status, including INACTIVE; Identity can apply its membership rules using this authoritative result.
