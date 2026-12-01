using BoldIdp.Application.Abstractions.Repositories;
using BoldIdp.Domain.Exports;
using BoldIdp.Domain.Reviews;
using BoldIdp.SharedKernel;
using Microsoft.Extensions.Logging;

namespace BoldIdp.Application.Exports;

/// <summary>Reasons recorded on an ExportJob that is created as FailedPermanent (S-009A §5). No failure is silent.</summary>
public static class ExportFailureReasons
{
    public const string MappingMissing = "MappingMissing";
    public const string DestinationMissing = "DestinationMissing";
    public const string ConfigurationInvalid = "ConfigurationInvalid";
    public const string MappingValidationFailure = "MappingValidationFailure";
    public const string PayloadGenerationFailure = "PayloadGenerationFailure";
}

/// <summary>
/// Reacts to the existing <see cref="ReviewCompleted"/> event (no new event type). Resolves the export mapping and destination from
/// the document's schema package, snapshots the outbound payload and creates the ExportJob. Single tenant: the event's tenant is
/// only used to read the review through the existing repository contract and is never stored on the job.
/// ExportMappingId and DestinationId are "{PackageId}:{Destination}"; ExportMappingVersion is the package version.
/// </summary>
public sealed class CreateExportJobHandler
{
    private readonly IExportJobRepository _jobs;
    private readonly IReviewRepository _reviews;
    private readonly BoldIdp.Domain.IDocumentRepository _documents;
    private readonly IExportMappingResolver _resolver;
    private readonly IPayloadBuilder _payloads;
    private readonly TimeProvider _time;
    private readonly ILogger<CreateExportJobHandler> _logger;

    public CreateExportJobHandler(IExportJobRepository jobs, IReviewRepository reviews, BoldIdp.Domain.IDocumentRepository documents, IExportMappingResolver resolver, IPayloadBuilder payloads, ILogger<CreateExportJobHandler> logger, TimeProvider? time = null)
    {
        _jobs = jobs;
        _reviews = reviews;
        _documents = documents;
        _resolver = resolver;
        _payloads = payloads;
        _logger = logger;
        _time = time ?? TimeProvider.System;
    }

    public async Task<ExportJob?> HandleAsync(ReviewCompleted completed, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(completed);
        var correlationId = completed.CorrelationId is { Length: > 0 } fromEvent ? fromEvent : CorrelationContext.Current is { Length: > 0 } c ? c : Guid.NewGuid().ToString("N");

        // Idempotency: a document gets one export job per review completion; a replayed event must not duplicate it.
        var existing = await _jobs.GetByDocumentAsync(completed.DocumentId, cancellationToken);
        if (existing.Count > 0)
        {
            _logger.LogInformation("ExportJob already exists for DocumentId={DocumentId}; ReviewCompleted ignored.", completed.DocumentId);
            return existing.First();
        }

        var now = _time.GetUtcNow();
        var createdBy = completed.ActorId?.ToString() ?? "system";
        var document = await _documents.GetByIdAsync(completed.DocumentId, cancellationToken);
        var schemaName = document?.SchemaName;

        var resolution = await _resolver.ResolveAsync(schemaName, cancellationToken);
        if (!resolution.IsValid)
        {
            return await FailAsync(completed.DocumentId, schemaName, resolution.MappingId, resolution.MappingVersion, resolution.DestinationId, correlationId, MapReason(resolution.FailureCode), createdBy, now, cancellationToken);
        }

        var mappingId = resolution.MappingId!;
        var mappingVersion = resolution.MappingVersion!;
        var destinationId = resolution.DestinationId!;

        var review = await _reviews.GetAsync(completed.TenantId, completed.ReviewId, cancellationToken);
        var values = review?.ApprovedData?.Fields
            // A repeated field name keeps its first occurrence under the plain name, the same rule as ExtractedFieldNaming (IDP-EX-006).
            .GroupBy(f => f.FieldName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().FieldValue, StringComparer.OrdinalIgnoreCase);
        if (values is null)
        {
            return await FailAsync(completed.DocumentId, schemaName, mappingId, mappingVersion, destinationId, correlationId, ExportFailureReasons.PayloadGenerationFailure, createdBy, now, cancellationToken);
        }

        var built = _payloads.Build(resolution.Mapping!, values);
        if (!built.Success)
        {
            return await FailAsync(completed.DocumentId, schemaName, mappingId, mappingVersion, destinationId, correlationId, ExportFailureReasons.MappingValidationFailure, createdBy, now, cancellationToken);
        }

        var job = ExportJob.CreatePending(completed.DocumentId, resolution.Package!.SchemaName, mappingId, mappingVersion, destinationId, correlationId, built.Snapshot, built.Hash, createdBy, now);
        await _jobs.SaveAsync(job, cancellationToken);
        _logger.LogInformation("ExportJob created JobId={JobId} DocumentId={DocumentId} CorrelationId={CorrelationId}", job.Id, job.DocumentId, correlationId);
        return job;
    }

    private static string MapReason(string? code) => code switch
    {
        ExportMappingIssueCodes.MappingMissing => ExportFailureReasons.MappingMissing,
        ExportMappingIssueCodes.DestinationMissing => ExportFailureReasons.DestinationMissing,
        ExportMappingIssueCodes.ConfigurationInvalid => ExportFailureReasons.ConfigurationInvalid,
        _ => ExportFailureReasons.MappingValidationFailure
    };

    private async Task<ExportJob> FailAsync(Guid documentId, string? schemaId, string? mappingId, string? mappingVersion, string? destinationId, string correlationId, string reason, string createdBy, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var job = ExportJob.CreateFailedPermanent(documentId, schemaId, mappingId, mappingVersion, destinationId, correlationId, reason, createdBy, now);
        await _jobs.SaveAsync(job, cancellationToken);
        _logger.LogWarning("ExportJob created as FailedPermanent JobId={JobId} DocumentId={DocumentId} Reason={Reason} CorrelationId={CorrelationId}", job.Id, documentId, reason, correlationId);
        return job;
    }
}
