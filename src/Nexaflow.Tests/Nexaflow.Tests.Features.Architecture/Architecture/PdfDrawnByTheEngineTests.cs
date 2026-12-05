using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Pdf;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Architecture;

/// <summary>
/// A PDF's pages are drawn by the engine alone: its <c>pdf</c> language reads a page's content into what it draws, whatever read the
/// document gives it fonts, pictures and colours, and its builder lays that out. The PDF feature edits, shows, prints and pictures
/// what the engine laid, so nothing in it reads a page's content, makes a piece of a drawing, or reads a document's resources for
/// drawing — as soon as it does, a second renderer has started beside the engine's, which no other toolkit can draw.
/// <para>
/// What the feature makes is read from what its code calls: a piece of a drawing constructed, or one a call hands back. A drawing
/// part named only in the signature of something it calls — a clip a builder's <c>Open</c> could take — is not one it makes.
/// </para>
/// </summary>
[TestClass]
[NoCoverage("architecture guard")]
public class PdfDrawnByTheEngineTests
{
    private const string Feature = "Nexaflow.Features.Pdf";

    /// <summary>What reads a page's content and draws it: a content stream's operators and graphics state, and glyphs as a font draws them.</summary>
    private static readonly string[] ContentReading = ["UglyToad.PdfPig.Graphics", "UglyToad.PdfPig.Rendering", "UglyToad.PdfPig.PdfFonts"];

    /// <summary>What a drawing is made of: a builder's marks, and the shapes, pictures and shaped text a medium makes for them.</summary>
    private static readonly Type[] DrawingParts =
        [typeof(LayoutMark), typeof(LayoutShape), typeof(LayoutPicture), typeof(ShapeBuilder), typeof(IShapedText), typeof(IShapedGlyphs)];

    /// <summary>What the engine asks of whoever read a document, to draw it.</summary>
    private static readonly Type[] ReadingForDrawing = [typeof(IPdfResources), typeof(IPdfFont)];

    [TestMethod]
    public void The_PDF_feature_reads_no_page_content_and_makes_no_drawing()
    {
        var feature = Assembly.Load(Feature);
        using var file = new PEReader(File.OpenRead(feature.Location));
        var metadata = file.GetMetadataReader();
        var parts = new DrawingPartNames(feature);
        var named = new TypesNamed();

        var found = new List<string>();
        foreach (var handle in metadata.TypeReferences)
            if (TypesNamed.Of(metadata, handle) is var name && ContentReading.Any(space => name.StartsWith(space + ".", StringComparison.Ordinal)))
                found.Add($"reads {name}");

        foreach (var handle in metadata.MemberReferences)
        {
            var reference = metadata.GetMemberReference(handle);
            var member = metadata.GetString(reference.Name);
            ImmutableArray<string> owner = reference.Parent.Kind switch
            {
                HandleKind.TypeReference => [TypesNamed.Of(metadata, (TypeReferenceHandle)reference.Parent)],
                HandleKind.TypeSpecification => metadata.GetTypeSpecification((TypeSpecificationHandle)reference.Parent).DecodeSignature(named, null),
                _ => [],
            };

            // A constructor makes what it belongs to; a method or a property hands back what it returns; a field holds what it is.
            var made = reference.GetKind() == MemberReferenceKind.Method
                ? member == ".ctor" ? owner : reference.DecodeMethodSignature(named, null).ReturnType
                : reference.DecodeFieldSignature(named, null);

            found.AddRange(made.Where(parts.Contains).Select(part => $"makes {part} through {owner.FirstOrDefault()}.{member}"));
        }

        found.AddRange(feature.GetTypes()
            .Where(static type => DrawingParts.Any(part => part.IsAssignableFrom(type)))
            .Select(static type => $"is {type.FullName}, a piece of a drawing"));

        Assert.AreEqual(0, found.Count,
            $"{Feature} reads a page's content or makes a piece of a drawing; the engine's pdf language and builder draw a page. " +
            $"Found: {string.Join("; ", found.Distinct().Order(StringComparer.Ordinal))}");
    }

    [TestMethod]
    public void The_PDF_feature_reads_nothing_of_a_document_for_drawing()
    {
        var readers = Assembly.Load(Feature).GetTypes()
            .Where(static type => ReadingForDrawing.Any(contract => contract.IsAssignableFrom(type)))
            .Select(static type => type.FullName)
            .ToList();

        Assert.AreEqual(0, readers.Count,
            $"{Feature} reads a document's fonts, pictures or colours for the engine; IO.Documents does. Readers: {string.Join(", ", readers)}");
    }

    /// <summary>Which of the names the feature's code uses are pieces of a drawing, in whichever assembly it reaches them.</summary>
    private sealed class DrawingPartNames(Assembly feature)
    {
        private readonly Assembly[] _reached = [.. feature.GetReferencedAssemblies().Select(Assembly.Load)];
        private readonly Dictionary<string, bool> _known = new(StringComparer.Ordinal);

        public bool Contains(string name)
        {
            if (_known.TryGetValue(name, out var part)) return part;

            var type = _reached.Select(assembly => assembly.GetType(name)).FirstOrDefault(static found => found is not null);
            return _known[name] = type is not null && DrawingParts.Any(drawing => drawing.IsAssignableFrom(type));
        }
    }

    /// <summary>Every type a signature names, by full name — a generic type and each of its arguments, an array by what it holds.</summary>
    private sealed class TypesNamed : ISignatureTypeProvider<ImmutableArray<string>, object?>
    {
        public static string Of(MetadataReader reader, TypeReferenceHandle handle)
        {
            var reference = reader.GetTypeReference(handle);
            var name = reader.GetString(reference.Name);
            return reference.ResolutionScope.Kind == HandleKind.TypeReference
                ? $"{Of(reader, (TypeReferenceHandle)reference.ResolutionScope)}+{name}"
                : $"{reader.GetString(reference.Namespace)}.{name}";
        }

        public ImmutableArray<string> GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind) => [Of(reader, handle)];

        public ImmutableArray<string> GetTypeFromSpecification(MetadataReader reader, object? genericContext, TypeSpecificationHandle handle, byte rawTypeKind) =>
            reader.GetTypeSpecification(handle).DecodeSignature(this, genericContext);

        public ImmutableArray<string> GetGenericInstantiation(ImmutableArray<string> genericType, ImmutableArray<ImmutableArray<string>> typeArguments) =>
            [.. genericType, .. typeArguments.SelectMany(static argument => argument)];

        public ImmutableArray<string> GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind) => [];

        public ImmutableArray<string> GetPrimitiveType(PrimitiveTypeCode typeCode) => [];

        public ImmutableArray<string> GetGenericTypeParameter(object? genericContext, int index) => [];

        public ImmutableArray<string> GetGenericMethodParameter(object? genericContext, int index) => [];

        public ImmutableArray<string> GetFunctionPointerType(MethodSignature<ImmutableArray<string>> signature) => [];

        public ImmutableArray<string> GetSZArrayType(ImmutableArray<string> elementType) => elementType;

        public ImmutableArray<string> GetArrayType(ImmutableArray<string> elementType, ArrayShape shape) => elementType;

        public ImmutableArray<string> GetByReferenceType(ImmutableArray<string> elementType) => elementType;

        public ImmutableArray<string> GetPointerType(ImmutableArray<string> elementType) => elementType;

        public ImmutableArray<string> GetPinnedType(ImmutableArray<string> elementType) => elementType;

        public ImmutableArray<string> GetModifiedType(ImmutableArray<string> modifier, ImmutableArray<string> unmodifiedType, bool isRequired) => unmodifiedType;
    }
}
