using MoneyGrowth.Api.Auth;
using MoneyGrowth.Api.Common.Endpoints;
using MoneyGrowth.Api.Common.Errors;
using MoneyGrowth.Api.Common.Pagination;
using MoneyGrowth.Api.Common.Validation;
using MoneyGrowth.Api.Domain;

namespace MoneyGrowth.Api.Features.Settlements;

public sealed class AdminSettlementEndpoints : IEndpoint
{
    public void Map(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder admin = app.MapGroup("/api/admin/settlements")
            .RequireAuthorization(Policies.AdminOnly)
            .WithTags("Admin Settlements");

        admin.MapPost("/generate", async (
            GenerateSettlementRequest request,
            ICurrentUser currentUser,
            ISettlementService settlements,
            CancellationToken ct) =>
        {
            Guid adminUserId = RequireUserId(currentUser);
            SettlementResponse settlement = await settlements.GenerateAsync(adminUserId, request, ct);
            return Results.Created($"/api/admin/settlements/{settlement.Id}", settlement);
        })
            .WithValidation<GenerateSettlementRequest>()
            .WithName("GenerateSettlement")
            .WithSummary("Generate a draft provider settlement")
            .WithDescription("The inclusive Cairo calendar dates are resolved to a half-open UTC period.")
            .Produces<SettlementResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        admin.MapGet("/", async (
            Guid? providerId,
            SettlementStatus? status,
            DateOnly? periodStart,
            DateOnly? periodEnd,
            int? page,
            int? pageSize,
            ISettlementService settlements,
            CancellationToken ct) =>
            Results.Ok(await settlements.GetAllAsync(
                providerId,
                status,
                periodStart,
                periodEnd,
                page,
                pageSize,
                ct)))
            .WithName("GetAdminSettlements")
            .WithSummary("List settlements with provider, status and period filters")
            .WithDescription("Returns paged settlements using optional provider, status, and inclusive period filters.")
            .Produces<PagedResult<SettlementResponse>>()
            .ProducesProblem(StatusCodes.Status400BadRequest);

        admin.MapGet("/{id:guid}", async (
            Guid id,
            ISettlementService settlements,
            CancellationToken ct) =>
            Results.Ok(await settlements.GetByIdAsync(id, ct)))
            .WithName("GetAdminSettlement")
            .WithSummary("Get settlement details and lines")
            .WithDescription("Returns the settlement and its generated allocation lines.")
            .Produces<SettlementResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        admin.MapPost("/{id:guid}/approve", async (
            Guid id,
            ICurrentUser currentUser,
            ISettlementService settlements,
            CancellationToken ct) =>
        {
            Guid adminUserId = RequireUserId(currentUser);
            return Results.Ok(await settlements.ApproveAsync(adminUserId, id, ct));
        })
            .WithName("ApproveSettlement")
            .WithSummary("Approve a draft settlement")
            .WithDescription("Moves a draft settlement to Approved if its current state permits approval.")
            .Produces<SettlementResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        admin.MapPost("/{id:guid}/pay", async (
            Guid id,
            PaySettlementRequest request,
            ICurrentUser currentUser,
            ISettlementService settlements,
            CancellationToken ct) =>
        {
            Guid adminUserId = RequireUserId(currentUser);
            return Results.Ok(await settlements.PayAsync(adminUserId, id, request, ct));
        })
            .WithValidation<PaySettlementRequest>()
            .WithName("PaySettlement")
            .WithSummary("Mark an approved settlement as paid")
            .WithDescription("Records payment details and changes an approved settlement to Paid.")
            .Produces<SettlementResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        admin.MapDelete("/{id:guid}", async (
            Guid id,
            ICurrentUser currentUser,
            ISettlementService settlements,
            CancellationToken ct) =>
        {
            Guid adminUserId = RequireUserId(currentUser);
            await settlements.DeleteDraftAsync(adminUserId, id, ct);
            return Results.NoContent();
        })
            .WithName("DeleteDraftSettlement")
            .WithSummary("Soft-delete a draft and release its lines for regeneration")
            .WithDescription("Deletes only draft settlements and rejects approved or paid deletions.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        admin.MapGet("/{id:guid}/export", async (
            Guid id,
            ISettlementService settlements,
            CancellationToken ct) =>
        {
            SettlementCsvResponse csv = await settlements.ExportAsync(id, ct);
            return Results.File(csv.Content, "text/csv; charset=utf-8", csv.FileName);
        })
            .WithName("ExportSettlementCsv")
            .WithSummary("Export settlement lines as UTF-8-BOM CSV")
            .WithDescription("Returns a formula-safe CSV export for the specified settlement.")
            .Produces(StatusCodes.Status200OK, contentType: "text/csv");
    }

    private static Guid RequireUserId(ICurrentUser currentUser)
        => currentUser.UserId ??
            throw new AppException(
                StatusCodes.Status401Unauthorized,
                "Unauthorized",
                "Not authenticated.");
}
