using BoldIdp.Application.Contracts.Integrations;
using BoldIdp.Application.Abstractions;
using BoldIdp.Domain.Integrations;
using BoldIdp.Infrastructure.Integrations;
using Microsoft.AspNetCore.Mvc;

namespace BoldIdp.Api.Controllers;

/// <summary>
/// Integration Destinations API — manage where approved documents go TO
/// </summary>
[ApiController]
[Route("api/v1/integrations/destinations")]
public sealed class IntegrationDestinationsController : ControllerBase
{
    private readonly IIntegrationDestinationRepository _repository;
    private readonly ISimpleIntegrationTrialService _trial;
    private readonly ILogger<IntegrationDestinationsController> _logger;

    public IntegrationDestinationsController(
        IIntegrationDestinationRepository repository,
        ISimpleIntegrationTrialService trial,
        ILogger<IntegrationDestinationsController> logger)
    {
        _repository = repository;
        _trial = trial;
        _logger = logger;
    }

    /// <summary>
    /// Get all integration destinations for the current tenant
    /// </summary>
    [HttpGet]
    [ProducesResponseType(typeof(IEnumerable<IntegrationDestinationResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ListDestinations(CancellationToken ct)
    {
        var tenantId = Guid.Parse("00000000-0000-0000-0000-000000000001");

        var destinations = await _repository.GetAllByTenantAsync(tenantId, ct);
        var responses = destinations.Select(MapToResponse).ToList();

        return Ok(responses);
    }

    /// <summary>
    /// Get destinations by type
    /// </summary>
    [HttpGet("by-type/{destinationType}")]
    [ProducesResponseType(typeof(IEnumerable<IntegrationDestinationResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetByType([FromRoute] string destinationType, CancellationToken ct)
    {
        if (!Enum.TryParse<IntegrationDestinationType>(destinationType, true, out var type))
        {
            return BadRequest(new { error = "Invalid destination type" });
        }

        var tenantId = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var destinations = await _repository.GetByTypeAsync(tenantId, type, ct);
        var responses = destinations.Select(MapToResponse).ToList();

        return Ok(responses);
    }

    /// <summary>
    /// Get a specific destination by ID
    /// </summary>
    [HttpGet("{id}")]
    [ProducesResponseType(typeof(IntegrationDestinationResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetDestination([FromRoute] Guid id, CancellationToken ct)
    {
        var tenantId = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var destination = await _repository.GetByIdAsync(id, tenantId, ct);

        if (destination == null)
        {
            return NotFound();
        }

        return Ok(MapToResponse(destination));
    }

    /// <summary>
    /// Create a new integration destination
    /// </summary>
    [HttpPost]
    [ProducesResponseType(typeof(IntegrationDestinationResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CreateDestination(
        [FromBody] CreateIntegrationDestinationRequest request,
        CancellationToken ct)
    {
        var tenantId = Guid.Parse("00000000-0000-0000-0000-000000000001");

        // Validation
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return BadRequest(new { error = "Name is required" });
        }

        if (!Enum.TryParse<IntegrationDestinationType>(request.DestinationType, true, out var destType))
        {
            return BadRequest(new { error = "Invalid destination type" });
        }

        if (!Enum.TryParse<AuthenticationMethod>(request.AuthMethod, true, out var authMethod))
        {
            return BadRequest(new { error = "Invalid authentication method" });
        }

        if (!Enum.TryParse<CredentialReference>(request.CredentialRef, true, out var credRef))
        {
            return BadRequest(new { error = "Invalid credential reference" });
        }

        if (!Enum.TryParse<DeliveryMode>(request.DeliveryMode, true, out var deliveryMode))
        {
            return BadRequest(new { error = "Invalid delivery mode" });
        }

        // Check for duplicate name
        if (await _repository.NameExistsAsync(request.Name, tenantId, null, ct))
        {
            return Conflict(new { error = "A destination with this name already exists" });
        }

        // Security: never allow inline credentials
        if (credRef == CredentialReference.Inline)
        {
            return BadRequest(new { error = "Inline credentials are not allowed. Use EnvironmentVariable or SecretStore." });
        }

        var destination = new IntegrationDestination
        {
            TenantId = tenantId,
            Name = request.Name,
            DestinationType = destType,
            AuthMethod = authMethod,
            CredentialRef = credRef,
            CredentialPath = request.CredentialPath,
            ConfigurationJson = request.ConfigurationJson,
            DeliveryMode = deliveryMode,
            Notes = request.Notes ?? string.Empty,
            Status = IntegrationConfigStatus.Draft,
            CreatedBy = User?.Identity?.Name ?? "system",
            UpdatedBy = User?.Identity?.Name ?? "system",
        };

        var created = await _repository.CreateAsync(destination, ct);
        _logger.LogInformation("Created integration destination {DestinationId} ({Name}) for tenant {TenantId}", created.Id, created.Name, tenantId);

        return CreatedAtAction(nameof(GetDestination), new { id = created.Id }, MapToResponse(created));
    }

    /// <summary>
    /// Update an existing integration destination
    /// </summary>
    [HttpPut("{id}")]
    [ProducesResponseType(typeof(IntegrationDestinationResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UpdateDestination(
        [FromRoute] Guid id,
        [FromBody] UpdateIntegrationDestinationRequest request,
        CancellationToken ct)
    {
        var tenantId = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var destination = await _repository.GetByIdAsync(id, tenantId, ct);

        if (destination == null)
        {
            return NotFound();
        }

        // Apply updates
        if (!string.IsNullOrWhiteSpace(request.Name))
        {
            if (request.Name != destination.Name && await _repository.NameExistsAsync(request.Name, tenantId, id, ct))
            {
                return Conflict(new { error = "A destination with this name already exists" });
            }
            destination.Name = request.Name;
        }

        if (!string.IsNullOrWhiteSpace(request.ConfigurationJson))
        {
            destination.ConfigurationJson = request.ConfigurationJson;
        }

        if (!string.IsNullOrWhiteSpace(request.CredentialPath))
        {
            destination.CredentialPath = request.CredentialPath;
        }

        if (!string.IsNullOrWhiteSpace(request.DeliveryMode))
        {
            if (!Enum.TryParse<DeliveryMode>(request.DeliveryMode, true, out var mode))
            {
                return BadRequest(new { error = "Invalid delivery mode" });
            }
            destination.DeliveryMode = mode;
        }

        if (request.Notes != null)
        {
            destination.Notes = request.Notes;
        }

        if (request.IsEnabled.HasValue)
        {
            destination.IsEnabled = request.IsEnabled.Value;
        }

        destination.UpdatedBy = User?.Identity?.Name ?? "system";
        destination.Version = request.Version;

        var updated = await _repository.UpdateAsync(destination, ct);
        _logger.LogInformation("Updated integration destination {DestinationId}", updated.Id);

        return Ok(MapToResponse(updated));
    }

    /// <summary>
    /// Delete an integration destination
    /// </summary>
    [HttpDelete("{id}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteDestination([FromRoute] Guid id, CancellationToken ct)
    {
        var tenantId = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var destination = await _repository.GetByIdAsync(id, tenantId, ct);

        if (destination == null)
        {
            return NotFound();
        }

        await _repository.DeleteAsync(id, tenantId, ct);
        _logger.LogInformation("Deleted integration destination {DestinationId}", id);

        return NoContent();
    }

    /// <summary>
    /// Test connection to a destination
    /// </summary>
    [HttpPost("{id}/test-connection")]
    [ProducesResponseType(typeof(TestIntegrationDestinationResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> TestConnection(
        [FromRoute] Guid id,
        [FromBody] TestIntegrationDestinationRequest? request,
        CancellationToken ct)
    {
        var tenantId = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var destination = await _repository.GetByIdAsync(id, tenantId, ct);

        if (destination == null)
        {
            return NotFound();
        }

        if (SimpleIntegrationTrialService.IsLocalInbox(destination.ConfigurationJson))
        {
            var result = await _trial.TestLocalInboxAsync(id, ct);
            return Ok(new TestIntegrationDestinationResponse
            {
                Result = result.Success ? ConnectionTestResult.Success.ToString() : ConnectionTestResult.FailedUnknown.ToString(),
                Message = result.Message,
                ErrorDetails = null,
                TestedAtUtc = DateTimeOffset.UtcNow,
            });
        }

        _logger.LogInformation("Testing connection to destination {DestinationId} ({DestinationType})", id, destination.DestinationType);
        return Ok(new TestIntegrationDestinationResponse
        {
            Result = ConnectionTestResult.NotTested.ToString(),
            Message = $"Connection test for {destination.DestinationType} is not yet implemented. Use mode=local-inbox for the no-network trial.",
            ErrorDetails = null,
            TestedAtUtc = DateTimeOffset.UtcNow,
        });
    }

    /// <summary>
    /// Lists JSON envelopes written by the local webhook inbox. No outbound call.
    /// </summary>
    [HttpGet("{id}/inbox")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ListInbox([FromRoute] Guid id, CancellationToken ct)
    {
        var tenantId = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var destination = await _repository.GetByIdAsync(id, tenantId, ct);
        if (destination == null)
        {
            return NotFound();
        }

        if (!SimpleIntegrationTrialService.IsLocalInbox(destination.ConfigurationJson))
        {
            return BadRequest(new { error = "Inbox listing is only available when configuration.mode is local-inbox." });
        }

        var deliveries = await _trial.ListInboxAsync(id, ct);
        return Ok(deliveries.Select(delivery => new
        {
            delivery.DeliveryId,
            delivery.RelativePath,
            delivery.WrittenAtUtc,
            delivery.PayloadJson,
        }));
    }

    /// <summary>
    /// Manually trigger delivery of documents to this destination
    /// </summary>
    [HttpPost("{id}/deliver")]
    [ProducesResponseType(typeof(ManualDeliveryResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ManualDelivery(
        [FromRoute] Guid id,
        [FromBody] ManualDeliveryRequest request,
        CancellationToken ct)
    {
        var tenantId = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var destination = await _repository.GetByIdAsync(id, tenantId, ct);

        if (destination == null)
        {
            return NotFound();
        }

        if (SimpleIntegrationTrialService.IsLocalInbox(destination.ConfigurationJson))
        {
            var delivered = await _trial.DeliverToLocalInboxAsync(id, request.DocumentIds.ToArray(), ct);
            return Ok(new ManualDeliveryResponse
            {
                DeliveryJobId = delivered.DeliveryJobId,
                Status = "Delivered",
                DocumentCount = delivered.DeliveredCount,
                Message = $"Wrote {delivered.DeliveredCount} envelope(s) to the local webhook inbox. No outbound call was made.",
            });
        }

        _logger.LogInformation("Manual delivery triggered for destination {DestinationId} with {DocumentCount} documents",
            id, request.DocumentIds.Count());

        return Ok(new ManualDeliveryResponse
        {
            DeliveryJobId = Guid.NewGuid(),
            Status = "NotImplemented",
            DocumentCount = request.DocumentIds.Count(),
            Message = "External delivery is not enabled. Create the destination with {\"mode\":\"local-inbox\"} to try delivery without a network change.",
        });
    }

    /// <summary>
    /// Get supported destination types
    /// </summary>
    [HttpGet("supported-types")]
    [ProducesResponseType(typeof(IEnumerable<object>), StatusCodes.Status200OK)]
    public IActionResult GetSupportedTypes()
    {
        var types = Enum.GetValues(typeof(IntegrationDestinationType))
            .Cast<IntegrationDestinationType>()
            .Select(t => new { id = (int)t, name = t.ToString() })
            .ToList();

        return Ok(types);
    }

    /// <summary>
    /// Get supported delivery modes
    /// </summary>
    [HttpGet("supported-delivery-modes")]
    [ProducesResponseType(typeof(IEnumerable<object>), StatusCodes.Status200OK)]
    public IActionResult GetSupportedDeliveryModes()
    {
        var modes = Enum.GetValues(typeof(DeliveryMode))
            .Cast<DeliveryMode>()
            .Select(m => new { id = (int)m, name = m.ToString() })
            .ToList();

        return Ok(modes);
    }

    private static IntegrationDestinationResponse MapToResponse(IntegrationDestination destination)
    {
        return new IntegrationDestinationResponse
        {
            Id = destination.Id,
            Name = destination.Name,
            DestinationType = destination.DestinationType.ToString(),
            Status = destination.Status.ToString(),
            AuthMethod = destination.AuthMethod.ToString(),
            CredentialRef = destination.CredentialRef.ToString(),
            ConfigurationJson = destination.ConfigurationJson,
            DeliveryMode = destination.DeliveryMode.ToString(),
            LastTestResult = destination.LastTestResult.ToString(),
            LastTestedAtUtc = destination.LastTestedAtUtc,
            LastDeliveryAtUtc = destination.LastDeliveryAtUtc,
            TotalDocumentsDelivered = destination.TotalDocumentsDelivered,
            TotalDeliveryFailures = destination.TotalDeliveryFailures,
            IsEnabled = destination.IsEnabled,
            CreatedAtUtc = destination.CreatedAtUtc,
            UpdatedAtUtc = destination.UpdatedAtUtc,
            Version = destination.Version,
        };
    }
}
