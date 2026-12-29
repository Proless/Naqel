using Microsoft.OpenApi;

namespace Naqel.Server;

/// <summary>
/// Gives every text of the OpenAPI description the same line endings wherever it's built. The texts come from the code's
/// comments, which the compiler keeps with the line endings of the system it runs on.
/// </summary>
internal sealed class DescriptionLines : OpenApiVisitorBase
{
    public static void MakeAlike(OpenApiDocument document) => new OpenApiWalker(new DescriptionLines()).Walk(document);

    public override void Visit(IOpenApiSchema schema)
    {
        if (schema is OpenApiSchema)
        {
            schema.Description = schema.Description?.ReplaceLineEndings("\n");
        }
    }

    // A schema that's referred to may be described where it's used, too
    public override void Visit(IOpenApiReferenceHolder referenceHolder)
    {
        if (referenceHolder is OpenApiSchemaReference { Reference: { Description: { } description } reference })
        {
            reference.Description = description.ReplaceLineEndings("\n");
        }
    }
}
