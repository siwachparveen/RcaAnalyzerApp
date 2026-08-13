using Engagifii.RcaAnalyzer.Domain.Screenshot;
using Engagifii.RcaAnalyzer.Persistence.Entities;
using Engagifii.RcaAnalyzer.Web.Auth;
using Engagifii.RcaAnalyzer.Web.Services;
using Engagifii.RcaAnalyzer.Web.Screenshot;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Text.Json;

namespace Engagifii.RcaAnalyzer.Web.Controllers;

[Authorize(Policy = AuthPolicies.CanRunAnalysis)]
[ApiController]
[Route("api/screenshot-analysis")]
public sealed class ScreenshotAnalysisController : ControllerBase
{
    private readonly ScreenshotAnalysisWorkflowService _workflow;
    private readonly CurrentUserService _currentUser;

    public ScreenshotAnalysisController(
        ScreenshotAnalysisWorkflowService workflow,
        CurrentUserService currentUser)
    {
        _workflow = workflow;
        _currentUser = currentUser;
    }

    [HttpPost]
    [RequestSizeLimit(6 * 1024 * 1024)]
    public async Task<IActionResult> Upload(IFormFile file, CancellationToken cancellationToken)
    {
        var user = await _currentUser.GetAsync();
        if (user is null)
        {
            return Unauthorized();
        }

        if (file is null || file.Length == 0)
        {
            return BadRequest(new { error = "Screenshot file is required." });
        }

        try
        {
            await using var stream = file.OpenReadStream();
            var result = await _workflow.UploadAndExtractAsync(
                user,
                stream,
                file.FileName,
                file.ContentType,
                correlationId: null,
                cancellationToken);

            return Ok(new
            {
                id = result.ScreenshotId,
                correlationId = result.CorrelationId,
                environmentHint = result.EnvironmentHint,
                context = result.Context,
                providerConfigured = _workflow.IsProviderConfigured
            });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken)
    {
        var user = await _currentUser.GetAsync();
        if (user is null)
        {
            return Unauthorized();
        }

        var entity = await _workflow.GetOwnedAsync(id, user.Id, user.Role == AppRoles.Administrator, cancellationToken);
        if (entity is null)
        {
            return NotFound();
        }

        return Ok(new
        {
            entity.Id,
            entity.CorrelationId,
            entity.Environment,
            entity.ExtractionStatus,
            entity.ValidationStatus,
            entity.ProviderName,
            entity.OriginalFileName,
            entity.ContentType,
            entity.FileSizeBytes,
            entity.UploadedAtUtc,
            context = DeserializeContext(entity.EditedContextJson ?? entity.ExtractedContextJson),
            validation = DeserializeValidation(entity.ValidationResultJson)
        });
    }

    [HttpGet("{id:guid}/source")]
    public async Task<IActionResult> Source(Guid id, CancellationToken cancellationToken)
    {
        var user = await _currentUser.GetAsync();
        if (user is null)
        {
            return Unauthorized();
        }

        var opened = await _workflow.OpenSourceAsync(id, user.Id, user.Role == AppRoles.Administrator, cancellationToken);
        if (opened is null)
        {
            return NotFound();
        }

        return File(opened.Value.Stream, opened.Value.ContentType);
    }

    private static ScreenshotAnalysisContext? DeserializeContext(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        return JsonSerializer.Deserialize<ScreenshotAnalysisContext>(json, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        });
    }

    private static ScreenshotValidationResult? DeserializeValidation(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        return JsonSerializer.Deserialize<ScreenshotValidationResult>(json, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        });
    }
}
