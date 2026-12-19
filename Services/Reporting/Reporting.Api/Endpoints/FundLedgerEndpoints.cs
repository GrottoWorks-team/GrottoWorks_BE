using BuildingBlocks.Security;
using BuildingBlocks.Web;
using Microsoft.AspNetCore.Mvc;
using Reporting.Api.Common;
using Reporting.Api.Requests;
using Reporting.Application.Finance;
using Reporting.Domain;
using Reporting.Domain.Finance;

namespace Reporting.Api.Endpoints;

/// <summary>
/// P1-5 "sổ quỹ" (01/12/2026): the parish keeps the actual cash book of a season — every amount really paid in or out
/// with its voucher, who handled it and when. It is append-only (a wrong row is voided with a reason) and it is what the
/// published money statement reports as fund balance.
/// </summary>
public static class FundLedgerEndpoints
{
    private static readonly string[] Readers =
        [GrottoWorksRoles.Parish, GrottoWorksRoles.Leader, GrottoWorksRoles.MaterialOfficer];

    public static void MapFundLedgerEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/seasons/{seasonId:guid}/fund-ledger").WithTags("Reports");

        group.MapGet("", ListAsync)
            .WithName("listFundTransactions")
            .RequireAuthorization(policy => policy.RequireRole(Readers))
            .Produces<PagedResponse<FundTransactionDto>>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapGet("/summary", SummaryAsync)
            .WithName("getFundLedgerSummary")
            .RequireAuthorization(policy => policy.RequireRole(Readers))
            .Produces<ApiResponse<FundLedgerSummaryDto>>()
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapPost("", RecordAsync)
            .WithName("recordFundTransaction")
            .RequireAuthorization(policy => policy.RequireRole(GrottoWorksRoles.Parish))
            .Accepts<RecordFundTransactionRequest>("application/json")
            .Produces<ApiResponse<FundTransactionDto>>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesValidationProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapPost("/{transactionId:guid}/void", VoidAsync)
            .WithName("voidFundTransaction")
            .RequireAuthorization(policy => policy.RequireRole(GrottoWorksRoles.Parish))
            .Accepts<VoidFundTransactionRequest>("application/json")
            .Produces<ApiResponse<FundTransactionDto>>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesValidationProblem(StatusCodes.Status422UnprocessableEntity);
    }

    private static async Task<IResult> ListAsync(
        Guid seasonId,
        HttpContext httpContext,
        ListFundLedgerQueryHandler handler,
        CancellationToken cancellationToken)
    {
        var reader = new QueryReader(httpContext.Request.Query, "from", "to", "kind", "page", "size");
        var (page, size) = reader.Paging();
        var kind = reader.Enum<FundTransactionKind>("kind");
        var query = new FundLedgerQuery(seasonId, reader.Date("from"), reader.Date("to"), kind, page, size);
        var (items, total) = await handler.HandleAsync(query, cancellationToken);
        return Results.Ok(ApiResults.Page(items, total, page, size, httpContext));
    }

    private static async Task<IResult> SummaryAsync(
        Guid seasonId,
        HttpContext httpContext,
        GetFundLedgerSummaryQueryHandler handler,
        CancellationToken cancellationToken) =>
        Results.Ok(ApiResults.Ok(await handler.HandleAsync(seasonId, cancellationToken), httpContext));

    private static async Task<IResult> RecordAsync(
        Guid seasonId,
        [FromBody] RecordFundTransactionRequest request,
        HttpContext httpContext,
        RecordFundTransactionCommandHandler handler,
        CancellationToken cancellationToken)
    {
        var dto = await handler.HandleAsync(
            new RecordFundTransactionCommand(
                seasonId,
                request.Kind,
                request.Category,
                request.Amount,
                request.OccurredOn,
                request.PaidByUserId,
                request.CounterpartyName,
                request.ReceiptReference,
                request.Description),
            cancellationToken);

        return Results.Created(
            $"/api/v1/seasons/{seasonId}/fund-ledger/{dto.Id}",
            ApiResults.Ok(dto, httpContext));
    }

    private static async Task<IResult> VoidAsync(
        Guid seasonId,
        Guid transactionId,
        [FromBody] VoidFundTransactionRequest request,
        HttpContext httpContext,
        VoidFundTransactionCommandHandler handler,
        CancellationToken cancellationToken) =>
        Results.Ok(ApiResults.Ok(
            await handler.HandleAsync(
                new VoidFundTransactionCommand(seasonId, transactionId, request.Reason),
                cancellationToken),
            httpContext));
}
