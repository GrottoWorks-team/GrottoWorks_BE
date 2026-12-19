using System.Text.Json;

namespace NotificationAudit.Application.Events;

public sealed partial class IntegrationEventIngestionHandler
{
    private static IReadOnlyList<NotificationCandidate> MapUpstreamWorkflow(IncomingIntegrationEvent message, out bool requiresContext)
    {
        requiresContext = false;
        var payload = message.Payload;
        Guid? recipient = null;
        Guid? reference = null;
        string? referenceType = null;
        string? title = null;
        string? body = null;

        switch (message.EventType)
        {
            case "purchase.request.submitted":
            {
                var requestId = GetGuid(payload, "purchaseRequestId");
                const string reviewTitle = "Purchase request awaiting review";
                const string reviewBody = "A purchase request is awaiting the parish committee's decision.";
                // PARISH now decides purchase requests: the audience resolver fans the request out to the committee.
                if (requestId is { } id && ReadRecipientIds(payload) is { Count: > 0 } committee)
                {
                    return committee
                        .Select(userId => new NotificationCandidate(userId, reviewTitle, reviewBody, "PURCHASE_REQUEST", id))
                        .ToList();
                }

                recipient = GetGuid(payload, "leaderUserId");
                reference = requestId;
                referenceType = "PURCHASE_REQUEST";
                title = reviewTitle;
                body = "A purchase request in your work area is awaiting a decision.";
                break;
            }
            case "purchase.request.decided":
                var decision = GetString(payload, "decision");
                if (decision is not ("APPROVED" or "REJECTED")) break;
                recipient = GetGuid(payload, "requestedByUserId");
                reference = GetGuid(payload, "purchaseRequestId");
                referenceType = "PURCHASE_REQUEST";
                title = decision == "APPROVED" ? "Purchase request approved" : "Purchase request rejected";
                body = decision == "APPROVED" ? "Your purchase request was approved." : "Your purchase request was rejected.";
                break;
            case "parish.distribution.issued":
                recipient = GetGuid(payload, "targetMaterialOfficerUserId");
                reference = GetGuid(payload, "parishDistributionId");
                referenceType = "PARISH_DISTRIBUTION";
                title = "Materials handed down from the parish store";
                body = "The parish issued materials to your work area. Confirm what arrived so stock is usable.";
                break;
            case "parish.distribution.received":
                recipient = GetGuid(payload, "issuedByUserId");
                reference = GetGuid(payload, "parishDistributionId");
                referenceType = "PARISH_DISTRIBUTION";
                title = "Hand-down confirmed";
                body = "The work area confirmed the materials issued from the parish store.";
                break;
            case "readiness.item.failed":
                if (!payload.TryGetProperty("mandatory", out var mandatory) ||
                    mandatory.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) break;
                if (!mandatory.GetBoolean()) return [];
                recipient = GetGuid(payload, "leaderUserId");
                reference = GetGuid(payload, "workAreaId");
                referenceType = "WORK_AREA";
                title = "Mandatory readiness item failed";
                body = "A mandatory readiness item failed in your work area.";
                break;
            case "recognition.entry.created":
                recipient = GetGuid(payload, "awardedToUserId");
                reference = GetGuid(payload, "recognitionPointId");
                referenceType = "RECOGNITION_POINT";
                title = "Contribution recognized";
                body = "A recognition entry has been recorded for your contribution.";
                break;
            // P2-8 (01/12/2026): three new flows now tell the people involved instead of leaving them to poll a page.
            case "material.stocktake.reviewed":
            {
                var stocktakeVerdict = GetString(payload, "decision");
                if (stocktakeVerdict is not ("APPROVED" or "REJECTED")) break;
                recipient = GetGuid(payload, "countedByUserId");
                reference = GetGuid(payload, "stocktakeId");
                referenceType = "STOCKTAKE";
                title = stocktakeVerdict == "APPROVED" ? "Stocktake approved" : "Stocktake rejected";
                var reason = GetString(payload, "reason");
                body = stocktakeVerdict == "APPROVED"
                    ? "The parish approved your stocktake and posted the stock corrections."
                    : $"The parish rejected your stocktake{(string.IsNullOrWhiteSpace(reason) ? "." : $": {reason}")}";
                break;
            }
            case "material.parish-return.decided":
            {
                var returnDecision = GetString(payload, "decision");
                if (returnDecision is not ("RECEIVED" or "CANCELLED")) break;
                recipient = GetGuid(payload, "issuedByUserId");
                reference = GetGuid(payload, "parishReturnId");
                referenceType = "PARISH_RETURN";
                title = returnDecision == "RECEIVED" ? "Return received by the parish store" : "Return cancelled";
                body = returnDecision == "RECEIVED"
                    ? "The usable quantity of your return sheet entered the parish warehouse."
                    : "The return sheet was cancelled; the materials stay in your work area.";
                break;
            }
            case "reporting.finance-statement.published":
            {
                var statementId = GetGuid(payload, "seasonFinanceStatementId");
                if (statementId is { } id && ReadRecipientIds(payload) is { Count: > 0 } audience)
                {
                    return audience
                        .Select(userId => new NotificationCandidate(userId, "Season money statement published",
                            "The parish published the end-of-season money statement, including the fund balance.",
                            "FINANCE_STATEMENT", id))
                        .ToList();
                }

                requiresContext = true;
                return [];
            }
        }

        if (!recipient.HasValue || !reference.HasValue || referenceType is null || title is null || body is null)
        {
            requiresContext = true;
            return [];
        }
        return [new NotificationCandidate(recipient.Value, title, body, referenceType, reference.Value)];
    }
}
