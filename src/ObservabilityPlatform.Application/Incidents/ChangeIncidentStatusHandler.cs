using ObservabilityPlatform.Application.Common;
using ObservabilityPlatform.Application.Identity;
using ObservabilityPlatform.Contracts.Incidents;
using ObservabilityPlatform.Domain.Audit;
using ObservabilityPlatform.Domain.Common;
using DomainIncident = ObservabilityPlatform.Domain.Incidents.Incident;
using DomainIncidentStatus = ObservabilityPlatform.Domain.Incidents.IncidentStatus;
using IncidentStatusTransitions = ObservabilityPlatform.Domain.Incidents.IncidentStatusTransitions;

namespace ObservabilityPlatform.Application.Incidents;

/// <summary>
/// <c>POST /api/v1/incidents/{id}/status-changes</c> (spec F5, Workflow C, ARCHITECTURE 7.4): a person moves an incident
/// to Reviewed, Muted or Reopened. The incident, its history record and the audit entry are saved together; a stale
/// <c>expectedVersion</c> is <c>409 concurrency-conflict</c>, a move D-002 doesn't allow <c>409
/// invalid-status-transition</c>, and an incident outside the person's scope <c>404</c>.
/// </summary>
public sealed class ChangeIncidentStatusHandler(
    IIncidentRepository incidents, IIncidentQueries queries, IUnitOfWork unitOfWork, IAuditTrail auditTrail, TimeProvider timeProvider)
{
    public const string StatusMessage = "status must be Reviewed, Muted or Reopened.";
    public const string ExpectedVersionMessage = "expectedVersion must be the statusVersion you last saw (1 or more).";

    public async Task<Result<IncidentDetails>> HandleAsync(
        SignedInUser actor, Guid incidentId, ChangeIncidentStatusRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(request);
        var errors = new List<DomainError>();
        if (!IncidentStatusTransitions.TryParse(request.Status?.Trim(), out var status))
        {
            errors.Add(DomainError.Validation(StatusMessage, "status"));
        }

        if (request.ExpectedVersion is not >= DomainIncident.InitialStatusVersion)
        {
            errors.Add(DomainError.Validation(ExpectedVersionMessage, "expectedVersion"));
        }

        if (errors.Count > 0)
        {
            return Result.Failure<IncidentDetails>(DomainError.Validation(errors));
        }

        var incident = await incidents.FindAsync(incidentId, cancellationToken);
        if (incident is null || !actor.CanAccessSource(incident.SourceId))
        {
            return Result.Failure<IncidentDetails>(IncidentErrors.IncidentNotFound);
        }

        var before = Snapshot(incident.Status, incident.StatusVersion);
        var changed = incident.ChangeStatus(
            status, request.ExpectedVersion!.Value, actor.Reference, request.Note, Guid.CreateVersion7(), timeProvider.GetUtcNow());
        if (changed.IsFailure)
        {
            return Result.Failure<IncidentDetails>(changed.Error);
        }

        incidents.AddStatusChange(incident, changed.Value);
        auditTrail.Record(new AuditDraft
        {
            Action = AuditActions.IncidentStatusChanged,
            Actor = AuditActor.ForUser(actor.Reference),
            TargetType = AuditTargets.Incident,
            TargetId = incident.Id.ToString(),
            Before = before,
            After = Snapshot(incident.Status, incident.StatusVersion),
            Note = changed.Value.Note,
        });

        var saved = await unitOfWork.SaveChangesAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return Result.Failure<IncidentDetails>(saved.Error);
        }

        var details = await queries.FindAsync(incident.Id, actor.Scope, cancellationToken);
        return details is null ? Result.Failure<IncidentDetails>(IncidentErrors.IncidentNotFound) : Result.Success(details);
    }

    private static string Snapshot(DomainIncidentStatus status, int statusVersion) =>
        AuditJson.Serialize(new { status = IncidentMapping.ToContract(status), statusVersion });
}
