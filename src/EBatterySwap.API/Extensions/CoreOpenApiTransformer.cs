using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace EBatterySwap.API.Extensions;

public sealed class CoreOpenApiTransformer(IApiDescriptionGroupCollectionProvider descriptions) : IOpenApiDocumentTransformer
{
    public Task TransformAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken ct)
    {
        document.Components ??= new();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        document.Components.SecuritySchemes["Bearer"] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http, Scheme = "bearer", BearerFormat = "JWT"
        };
        var publicOperations = descriptions.ApiDescriptionGroups.Items.SelectMany(x => x.Items)
            .Where(x => x.ActionDescriptor.EndpointMetadata.OfType<IAllowAnonymous>().Any())
            .Select(x => $"/{x.RelativePath}:{x.HttpMethod}".ToUpperInvariant()).ToHashSet();
        foreach (var path in document.Paths)
        {
            if (path.Value.Operations is null) continue;
            foreach (var operation in path.Value.Operations)
            {
                if (!publicOperations.Contains($"{path.Key}:{operation.Key}".ToUpperInvariant()))
                {
                    operation.Value.Security ??= [];
                    operation.Value.Security.Add(new OpenApiSecurityRequirement
                    {
                        [new OpenApiSecuritySchemeReference("Bearer", document)] = []
                    });
                }
            }
        }
        return Task.CompletedTask;
    }
}
