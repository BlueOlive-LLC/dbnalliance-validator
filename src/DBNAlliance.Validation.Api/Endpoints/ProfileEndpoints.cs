using DBNAlliance.Validation.Profiles;
using DBNAlliance.Validation.Reports;
using DBNAlliance.Validation.Schemas;
using DBNAlliance.Validation.Schematron;
using Microsoft.AspNetCore.Http.HttpResults;

namespace DBNAlliance.Validation.Api.Endpoints;

/// <summary>Business rules for a profile, if DBNAlliance publishes any.</summary>
public sealed record BusinessRulesInfo(string RuleSet, string QueryBinding, int Assertions);

/// <summary>A supported document type.</summary>
public sealed record ProfileSummary(
    string Id,
    string Name,
    string Specification,
    string RootElement,
    string RootNamespace,
    string? CustomizationId,
    BusinessRulesInfo? BusinessRules,
    bool SchemaValidationAvailable);

/// <summary>A profile with every rule it applies.</summary>
public sealed record ProfileDetail(ProfileSummary Profile, IReadOnlyList<RuleDescription> Rules);

/// <summary>Version and configuration of this service.</summary>
public sealed record AboutInfo(
    string Version,
    RulesSource RulesSource,
    IReadOnlyList<string> RuleOverrides,
    bool SchemaValidationConfigured,
    IReadOnlyList<string> SchemaNamespaces,
    long MaxDocumentBytes,
    IReadOnlyList<string> ExtensionFunctions);

/// <summary>Read-only endpoints describing what the validator supports.</summary>
public static class ProfileEndpoints
{
    public static IEndpointRouteBuilder MapProfileEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1").WithTags("Profiles");

        group.MapGet("/profiles", (RuleSetCatalog rules, XsdSchemaProvider schemas) =>
                TypedResults.Ok(DocumentProfiles.All.Select(p => Summarize(p, rules, schemas)).ToList()))
            .WithName("ListProfiles")
            .WithSummary("List supported document types")
            .WithDescription("Every DBNAlliance document type the validator recognizes, with the business rules and schema used for each. Pass an `id` as the `profile` parameter of the validate endpoint to skip detection.");

        group.MapGet("/profiles/{id}", Results<Ok<ProfileDetail>, NotFound<ProblemDetailsMessage>> (string id, RuleSetCatalog rules, XsdSchemaProvider schemas) =>
            {
                var profile = DocumentProfiles.Find(id);
                if (profile is null)
                {
                    return TypedResults.NotFound(new ProblemDetailsMessage($"No profile '{id}'."));
                }

                return TypedResults.Ok(new ProfileDetail(Summarize(profile, rules, schemas), rules.For(profile)?.Rules ?? []));
            })
            .WithName("GetProfile")
            .WithSummary("Get a document type and its rules")
            .WithDescription("Returns the profile and every business rule it applies: rule ID, context, test, severity and the official DBNAlliance message.");

        group.MapGet("/about", (RuleSetCatalog rules, XsdSchemaProvider schemas, Microsoft.Extensions.Options.IOptions<ValidatorApiOptions> options) =>
                TypedResults.Ok(new AboutInfo(
                    RuleSetCatalog.LibraryVersion,
                    rules.Source,
                    rules.OverriddenFiles,
                    schemas.IsConfigured,
                    schemas.AvailableNamespaces.ToList(),
                    options.Value.MaxDocumentBytes,
                    RuleSetCatalog.SupportedXPathExtensions)))
            .WithName("About")
            .WithSummary("Service version and rule source")
            .WithDescription("The validator version, the exact DBNAlliance rules commit in use, and whether XSD validation is configured.");

        return app;
    }

    private static ProfileSummary Summarize(DocumentProfile profile, RuleSetCatalog rules, XsdSchemaProvider schemas)
    {
        var ruleSet = rules.For(profile);
        return new ProfileSummary(
            profile.Id,
            profile.Name,
            profile.Specification,
            profile.RootElement,
            profile.RootNamespace,
            profile.CustomizationId,
            ruleSet is null ? null : new BusinessRulesInfo(ruleSet.Name, ruleSet.QueryBinding, ruleSet.AssertionCount),
            schemas.AvailableNamespaces.Contains(profile.RootNamespace));
    }
}

/// <summary>A short error message.</summary>
public sealed record ProblemDetailsMessage(string Detail);
