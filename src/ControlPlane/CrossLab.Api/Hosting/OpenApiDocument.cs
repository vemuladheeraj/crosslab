using System.Globalization;
using System.Text.RegularExpressions;
using CrossLab.Api.Access;
using CrossLab.Application;
using CrossLab.Contracts;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace CrossLab.Api.Hosting;

/// <summary>
/// Completes the generated OpenAPI document with what the framework cannot know: how callers sign in, which
/// permission an operation needs and which errors every operation can return. The node agent's own endpoints
/// are left out: they are not a public contract.
/// </summary>
internal static partial class OpenApiDocument
{
    public const string Name = "v1";
    private const string Bearer = "bearer";
    private const string Problem = "ProblemDetails";

    public static IServiceCollection AddCrossLabOpenApi(this IServiceCollection services) => services.AddOpenApi(Name, options =>
    {
        options.ShouldInclude = description => RuleOf(description.ActionDescriptor.EndpointMetadata) is { Kind: not AccessKind.OwnSecret };
        options.AddDocumentTransformer((document, _, _) =>
        {
            document.Info = new OpenApiInfo
            {
                Title = "CrossLab API",
                Version = ProductVersion.Text,
                Description = "Manages browser and Android sessions, evidence, test runs and nodes. Automate the sessions themselves with "
                    + "Selenium, Playwright or Appium, using the address that creating a session returns.",
                License = new OpenApiLicense { Name = "Apache-2.0", Url = new Uri("https://www.apache.org/licenses/LICENSE-2.0") },
            };

            // Clients supply their own server; the one generated here would be whichever address was used.
            document.Servers = [new OpenApiServer { Url = "/", Description = "This installation" }];
            document.Components ??= new OpenApiComponents();
            document.Components.SecuritySchemes = new Dictionary<string, IOpenApiSecurityScheme>
            {
                [Bearer] = new OpenApiSecurityScheme
                {
                    Type = SecuritySchemeType.Http,
                    Scheme = Bearer,
                    Description = "An API key (clk_…), or the access token of a sign-in with ?tokens=true. Rate limits: 429 with Retry-After.",
                },
            };
            return Task.CompletedTask;
        });
        options.AddOperationTransformer((operation, context, _) =>
        {
            var rule = RuleOf(context.Description.ActionDescriptor.EndpointMetadata);
            operation.Responses ??= [];
            operation.Summary ??= Words().Replace(operation.OperationId ?? string.Empty, m => " " + m.Value.ToLowerInvariant());
            if (rule is null or { Kind: AccessKind.Public })
            {
                AddProblem(operation, StatusCodes.Status429TooManyRequests, "Too many requests. Wait for the time in Retry-After.");
                return Task.CompletedTask;
            }

            operation.Security = [new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference(Bearer, context.Document)] = [] }];
            operation.Description = string.Join(' ', new[]
            {
                operation.Description,
                rule.Kind switch
                {
                    AccessKind.Permission => $"Needs the {rule.Permission} permission.",
                    AccessKind.Person => "For people only: API keys are refused.",
                    AccessKind.PlatformAdmin => "For the administrator of the installation only.",
                    _ => null,
                },
            }.Where(t => !string.IsNullOrEmpty(t)));
            if (rule.Kind == AccessKind.Permission)
            {
                operation.Parameters ??= [];
                operation.Parameters.Add(new OpenApiParameter
                {
                    Name = CrossLabHeaders.Organization,
                    In = ParameterLocation.Header,
                    Description = "The organization to act in, for people who belong to several. An API key belongs to one and ignores it.",
                    Schema = new OpenApiSchema { Type = JsonSchemaType.String, Format = "uuid" },
                });
            }

            AddProblem(operation, StatusCodes.Status401Unauthorized, "No valid credential.");
            AddProblem(operation, StatusCodes.Status403Forbidden, "The credential does not allow this.");
            AddProblem(operation, StatusCodes.Status429TooManyRequests, "Too many requests, or a limit of the installation is reached.");
            if (context.Description.RelativePath?.Contains('{', StringComparison.Ordinal) == true)
            {
                AddProblem(operation, StatusCodes.Status404NotFound, "It does not exist, or the credential may not see it.");
            }

            if (context.Description.HttpMethod is not "GET")
            {
                AddProblem(operation, StatusCodes.Status400BadRequest, "The request is not valid. 'errors' names the fields.");
                AddProblem(operation, StatusCodes.Status409Conflict, "The current state does not allow this.");
            }

            return Task.CompletedTask;

            void AddProblem(OpenApiOperation target, int status, string description) =>
                target.Responses![status.ToString(CultureInfo.InvariantCulture)] = new OpenApiResponse
                {
                    Description = description,
                    Content = new Dictionary<string, OpenApiMediaType>
                    {
                        ["application/problem+json"] = new() { Schema = new OpenApiSchemaReference(Problem, context.Document) },
                    },
                };
        });
        options.AddSchemaTransformer((schema, _, _) =>
        {
            // The server also reads numbers from strings. That is leniency, not something to generate clients for.
            if (schema.Type is { } type && (type & (JsonSchemaType.Integer | JsonSchemaType.Number)) != 0)
            {
                schema.Type = type & ~JsonSchemaType.String;
                schema.Pattern = null;
            }

            return Task.CompletedTask;
        });
        options.AddDocumentTransformer((document, _, _) =>
        {
            document.Components!.Schemas ??= new Dictionary<string, IOpenApiSchema>();

            // The comments keep the line breaks of the source files, which differ between systems.
            foreach (var schema in document.Components.Schemas.Values.SelectMany(s => (s.Properties?.Values ?? []).Prepend(s)).OfType<OpenApiSchema>())
            {
                schema.Description = schema.Description is { } text ? Spaces().Replace(text, " ").Trim() : null;
            }

            document.Components.Schemas[Problem] = new OpenApiSchema
            {
                Type = JsonSchemaType.Object,
                Description = "An error (RFC 9457). Show 'detail' to people; decide by the status code.",
                Properties = new Dictionary<string, IOpenApiSchema>
                {
                    ["type"] = new OpenApiSchema { Type = JsonSchemaType.String | JsonSchemaType.Null },
                    ["title"] = new OpenApiSchema { Type = JsonSchemaType.String | JsonSchemaType.Null },
                    ["status"] = new OpenApiSchema { Type = JsonSchemaType.Integer, Format = "int32" },
                    ["detail"] = new OpenApiSchema { Type = JsonSchemaType.String | JsonSchemaType.Null },
                    ["traceId"] = new OpenApiSchema { Type = JsonSchemaType.String | JsonSchemaType.Null },
                    ["errors"] = new OpenApiSchema
                    {
                        Type = JsonSchemaType.Object | JsonSchemaType.Null,
                        Description = "Messages by field, for status 400.",
                        AdditionalProperties = new OpenApiSchema { Type = JsonSchemaType.Array, Items = new OpenApiSchema { Type = JsonSchemaType.String } },
                    },
                },
            };
            return Task.CompletedTask;
        });
    });

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex("(?<=[a-z])[A-Z]")]
    private static partial Regex Words();

    private static AccessRule? RuleOf(IEnumerable<object> metadata) => metadata.OfType<AccessRule>().LastOrDefault();
}
