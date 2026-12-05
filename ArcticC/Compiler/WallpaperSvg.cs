using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using System.Xml;
using System.Xml.Linq;

namespace ArcticC.Compiler;

/// <summary>Rasterizes the static, self-contained SVG subset used by desktop wallpapers.</summary>
internal static class WallpaperSvg
{
    internal const int MaximumSourceBytes = 12 * 1024 * 1024;
    private const int MaximumVectorCharacters = 256 * 1024;
    private const int MaximumEmbeddedBytes = 8 * 1024 * 1024;
    private const int MaximumEmbeddedDimension = 2048;
    private const int MaximumEmbeddedPixels = 16 * 1024 * 1024;
    private const string InlinePngPrefix = "data:image/png;base64,";
    private const int MaximumCanvasWidth = 2048;
    private const int MaximumCanvasHeight = 2048;
    private const int MaximumElements = 512;
    private const int MaximumDepth = 24;
    private const int MaximumOpacityLayers = 2;
    private const int MaximumVertices = 16_384;
    private const int MaximumEdges = 32_768;
    private const long MaximumRasterWork = 100_000_000;
    private const float MaximumCoordinate = 1_000_000;
    private static readonly XNamespace SvgNamespace = "http://www.w3.org/2000/svg";

    internal static BootPng Load(string path, int width, int height, bool cover = false)
    {
        if (width is < 1 or > MaximumCanvasWidth || height is < 1 or > MaximumCanvasHeight)
            throw Invalid(path, $"An SVG canvas must fit within {MaximumCanvasWidth}×{MaximumCanvasHeight} pixels.");

        try
        {
            using FileStream source = File.OpenRead(path);
            if (source.Length > MaximumSourceBytes)
                throw Invalid(path, $"An SVG source must fit in {MaximumSourceBytes} bytes.");

            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = MaximumSourceBytes,
                IgnoreComments = true,
                IgnoreProcessingInstructions = true,
            };
            using XmlReader reader = XmlReader.Create(source, settings);
            XElement root = XDocument.Load(reader).Root ?? throw new FormatException("Expected a root svg element.");
            return new Rasterizer(path, width, height).Render(root, cover);
        }
        catch (Exception exception) when (exception is XmlException or FormatException or IOException or
            InvalidDataException or UnauthorizedAccessException)
        {
            throw Invalid(path, exception.Message);
        }
    }

    private static NativeCompilationException Invalid(string path, string reason) =>
        new($"{path}: Invalid wallpaper SVG. {reason}");

    private sealed class Rasterizer(string path, int width, int height)
    {
        private readonly Dictionary<string, LinearGradient> gradients = new(StringComparer.Ordinal);
        private readonly byte[] coverage = new byte[width];
        private FloatBounds viewport;
        private int vertices;
        private int embeddedPixels;
        private long rasterWork;

        internal BootPng Render(XElement root, bool cover)
        {
            if (ElementName(root) != "svg")
                throw new FormatException("Expected a root svg element.");
            XElement[] elements = root.Descendants().Take(MaximumElements + 1).ToArray();
            if (elements.Length > MaximumElements)
                throw new FormatException($"An SVG may contain at most {MaximumElements} elements.");
            CheckVectorBudget(root, elements);

            CheckAttributes(root, ["viewBox", "width", "height", "version", "preserveAspectRatio"], presentation: true);
            viewport = ReadViewport(root);
            foreach (XElement definitions in root.Elements().Where(element => ElementName(element) == "defs"))
                ReadDefinitions(definitions);

            float scaleX = width / viewport.Width;
            float scaleY = height / viewport.Height;
            if (cover)
                scaleX = scaleY = Math.Max(scaleX, scaleY);
            var center = new Vector2((width - viewport.Width * scaleX) / 2, (height - viewport.Height * scaleY) / 2);
            Matrix3x2 transform = Matrix3x2.CreateTranslation(-viewport.Min) * Matrix3x2.CreateScale(scaleX, scaleY) *
                Matrix3x2.CreateTranslation(center);
            if (elements is [XElement image] && ElementName(image) == "image" &&
                ReadOpacity(Attribute(root, "opacity"), 1) == 1)
                return RenderSingleImage(root, image, transform);

            var pixels = new byte[width * height * 4];
            RenderElement(root, transform, PaintStyle.Default, pixels, depth: 0, layers: 0);
            return new BootPng(width, height, pixels);
        }

        private BootPng RenderSingleImage(XElement root, XElement element, Matrix3x2 transform)
        {
            CheckContent(root, isGroup: true);
            CheckContent(element, isGroup: false);
            CheckAttributes(element, GeometryAttributes("image"), presentation: true);
            _ = ReadStyle(element, ReadStyle(root, PaintStyle.Default));
            transform = ReadTransform(Attribute(element, "transform")) * ReadTransform(Attribute(root, "transform")) * transform;
            EmbeddedImage image = ReadImage(element);
            float opacity = ReadOpacity(Attribute(element, "opacity"), 1);
            if (opacity == 1 && image.Source.Width == width && image.Source.Height == height &&
                transform.M12 == 0 && transform.M21 == 0 &&
                NearlyEquals(Transform(image.Bounds.Min, transform), Vector2.Zero) &&
                NearlyEquals(Transform(image.Bounds.Max, transform), new Vector2(width, height)))
                return image.Source;

            var pixels = new byte[width * height * 4];
            RenderImage(image, transform, opacity, pixels);
            return new BootPng(width, height, pixels);
        }

        private static bool NearlyEquals(Vector2 actual, Vector2 expected) =>
            Vector2.DistanceSquared(actual, expected) < 0.000001f;

        private static void CheckVectorBudget(XElement root, XElement[] elements)
        {
            long characters = 0;
            foreach (XElement element in elements.Prepend(root))
            {
                characters += element.Name.LocalName.Length;
                foreach (XAttribute attribute in element.Attributes())
                {
                    if (element.Name.LocalName != "image" || attribute.Name != "href")
                        characters += attribute.Name.LocalName.Length + attribute.Value.Length;
                }
                foreach (XText text in element.Nodes().OfType<XText>())
                    characters += text.Value.Length;
                if (characters > MaximumVectorCharacters)
                    throw new FormatException($"An SVG may contain at most {MaximumVectorCharacters} vector markup characters.");
            }
        }

        private FloatBounds ReadViewport(XElement root)
        {
            if (Attribute(root, "viewBox") is not { } box)
                return new FloatBounds(Vector2.Zero, new Vector2(
                    PositiveLength(Attribute(root, "width"), width), PositiveLength(Attribute(root, "height"), height)));

            var data = new NumberStream(box);
            Vector2 origin = data.Point();
            Vector2 size = data.Point();
            data.RequireEnd();
            if (size.X <= 0 || size.Y <= 0)
                throw new FormatException("The viewBox dimensions must be positive.");
            return new FloatBounds(origin, origin + size);
        }

        private void ReadDefinitions(XElement definitions)
        {
            CheckAttributes(definitions, [], presentation: false);
            foreach (XElement element in definitions.Elements())
            {
                if (ElementName(element) != "linearGradient")
                    throw new FormatException("Only local linearGradient definitions are supported in defs.");
                CheckAttributes(element, ["id", "x1", "y1", "x2", "y2", "gradientUnits", "gradientTransform", "spreadMethod"],
                    presentation: false);
                string id = Attribute(element, "id") ?? throw new FormatException("A linearGradient requires an id.");
                if (!ValidId(id) || gradients.ContainsKey(id))
                    throw new FormatException($"Invalid or duplicate linearGradient id '{id}'.");
                bool objectBounds = Attribute(element, "gradientUnits") switch
                {
                    null or "objectBoundingBox" => true,
                    "userSpaceOnUse" => false,
                    _ => throw new FormatException("Unknown linearGradient units."),
                };
                if (Attribute(element, "spreadMethod") is not (null or "pad"))
                    throw new FormatException("A linearGradient only supports spreadMethod='pad'.");
                if (gradients.Count >= 32)
                    throw new FormatException("An SVG may contain at most 32 linear gradients.");

                FloatBounds units = objectBounds ? new FloatBounds(Vector2.Zero, Vector2.One) : viewport;
                var start = new Vector2(GradientLength("x1", 0, units.Min.X, units.Width), GradientLength("y1", 0, units.Min.Y, units.Height));
                var end = new Vector2(GradientLength("x2", 1, units.Min.X, units.Width), GradientLength("y2", 0, units.Min.Y, units.Height));
                Matrix3x2 transform = ReadTransform(Attribute(element, "gradientTransform"));
                Stop[] stops = ReadStops(element);
                gradients.Add(id, new LinearGradient(start, end - start, objectBounds, transform, stops));

                float GradientLength(string name, float fallback, float origin, float size)
                {
                    string? value = Attribute(element, name);
                    return value is null ? origin + fallback * size : Length(value, size, origin);
                }
            }
        }

        private static Stop[] ReadStops(XElement gradient)
        {
            var stops = new List<Stop>();
            float previous = 0;
            foreach (XElement element in gradient.Elements())
            {
                if (ElementName(element) != "stop" || element.HasElements || stops.Count >= 32)
                    throw new FormatException("A linearGradient supports up to 32 stop elements.");
                CheckAttributes(element, ["offset", "stop-color", "stop-opacity"], presentation: false);
                float offset = Math.Clamp(Length(Attribute(element, "offset") ?? "0", percentageBasis: 1), previous, 1);
                Rgba color = ReadColor(Attribute(element, "stop-color") ?? "black");
                color = color with { A = ToByte(color.A * ReadOpacity(Attribute(element, "stop-opacity"), 1)) };
                stops.Add(new Stop(offset, color));
                previous = offset;
            }
            if (stops.Count == 0)
                throw new FormatException("A linearGradient requires at least one stop.");
            return stops.ToArray();
        }

        private void RenderElement(XElement element, Matrix3x2 transform, PaintStyle inherited, byte[] destination, int depth, int layers)
        {
            if (depth > MaximumDepth)
                throw new FormatException($"An SVG supports up to {MaximumDepth} nested levels.");
            string kind = ElementName(element);
            if (kind == "defs" && depth == 1)
                return;
            if (kind is "title" or "desc")
            {
                CheckAttributes(element, [], presentation: false);
                if (element.HasElements)
                    throw new FormatException("SVG title and desc may only contain text.");
                return;
            }

            bool group = depth == 0 || kind == "g";
            if (depth != 0)
                CheckAttributes(element, GeometryAttributes(kind), presentation: true);
            CheckContent(element, group);

            PaintStyle style = ReadStyle(element, inherited);
            transform = ReadTransform(Attribute(element, "transform")) * transform;
            float opacity = ReadOpacity(Attribute(element, "opacity"), 1);
            if (opacity < 1 && (group || kind != "image" && style.Fill is not null && style.Stroke is not null))
            {
                if (layers >= MaximumOpacityLayers)
                    throw new FormatException($"An SVG supports up to {MaximumOpacityLayers} nested opacity layers.");
                Charge((long)width * height);
                var buffer = new byte[destination.Length];
                RenderContents(element, kind, group, transform, style, buffer, depth, layers + 1, 1);
                for (int i = 0; i < buffer.Length; i += 4)
                    Blend(destination, i, new Rgba(buffer[i], buffer[i + 1], buffer[i + 2], buffer[i + 3]), opacity);
                return;
            }
            RenderContents(element, kind, group, transform, style, destination, depth, layers, opacity);
        }

        private static void CheckContent(XElement element, bool isGroup)
        {
            if ((!isGroup && element.HasElements) || element.Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value)))
                throw new FormatException($"Unexpected content in SVG element '{element.Name.LocalName}'.");
        }

        private void RenderContents(XElement element, string kind, bool group, Matrix3x2 transform, PaintStyle style,
            byte[] destination, int depth, int layers, float opacity)
        {
            if (group)
            {
                foreach (XElement child in element.Elements())
                    RenderElement(child, transform, style, destination, depth + 1, layers);
                return;
            }

            if (kind == "image")
            {
                RenderImage(ReadImage(element), transform, opacity, destination);
                return;
            }

            List<Contour> contours = ReadGeometry(element, kind, transform);
            vertices += contours.Sum(contour => contour.Points.Length);
            if (vertices > MaximumVertices)
                throw new FormatException($"An SVG may produce at most {MaximumVertices} path vertices.");
            if (contours.Count == 0)
                return;
            FloatBounds shapeBounds = BoundsOf(contours.SelectMany(contour => contour.Points));
            if (style.Fill is Paint fill && kind != "line")
                RenderPaint(contours, transform, shapeBounds, fill, style.EvenOdd, style.FillOpacity * opacity, destination);
            if (style.Stroke is Paint stroke && style.StrokeWidth > 0)
                RenderPaint(Stroke(contours, style), transform, shapeBounds, stroke, evenOdd: false, style.StrokeOpacity * opacity, destination);
        }

        private EmbeddedImage ReadImage(XElement element)
        {
            var origin = new Vector2(
                Length(Attribute(element, "x") ?? "0", viewport.Width, viewport.Min.X),
                Length(Attribute(element, "y") ?? "0", viewport.Height, viewport.Min.Y));
            var size = new Vector2(
                Nonnegative(Length(Attribute(element, "width") ?? "0", viewport.Width), "image width"),
                Nonnegative(Length(Attribute(element, "height") ?? "0", viewport.Height), "image height"));
            string aspectRatio = Attribute(element, "preserveAspectRatio") ?? "xMidYMid meet";
            if (aspectRatio is not ("none" or "xMidYMid" or "xMidYMid meet"))
                throw new FormatException("An embedded SVG image supports preserveAspectRatio='none' or 'xMidYMid meet'.");

            string href = Attribute(element, "href") ?? string.Empty;
            if (!href.StartsWith(InlinePngPrefix, StringComparison.Ordinal))
                throw new FormatException("SVG image href must contain an inline base64 PNG (data:image/png;base64,...).");
            ReadOnlySpan<char> encoded = href.AsSpan(InlinePngPrefix.Length);
            if (encoded.IsEmpty || encoded.Length > (MaximumEmbeddedBytes + 2) / 3 * 4)
                throw new FormatException($"An embedded PNG must fit in {MaximumEmbeddedBytes} bytes.");

            var png = new byte[(encoded.Length + 3) / 4 * 3];
            if (!Convert.TryFromBase64Chars(encoded, png, out int decoded) || decoded == 0 || decoded > MaximumEmbeddedBytes)
                throw new FormatException("Invalid base64 data in the embedded PNG.");
            if (decoded >= 24 && png.AsSpan(12, 4).SequenceEqual("IHDR"u8))
            {
                uint pngWidth = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(16));
                uint pngHeight = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(20));
                if (pngWidth is < 1 or > MaximumEmbeddedDimension || pngHeight is < 1 or > MaximumEmbeddedDimension)
                    throw new FormatException($"An embedded PNG must fit within {MaximumEmbeddedDimension}×{MaximumEmbeddedDimension} pixels.");
                embeddedPixels += (int)(pngWidth * pngHeight);
                if (embeddedPixels > MaximumEmbeddedPixels)
                    throw new FormatException("The SVG exceeds the total embedded PNG pixel limit.");
                Charge((long)pngWidth * pngHeight);
            }

            BootPng source = BootPng.Decode(path, png.AsSpan(0, decoded), MaximumEmbeddedDimension);
            if (aspectRatio != "none")
            {
                float scale = Math.Min(size.X / source.Width, size.Y / source.Height);
                var fitted = new Vector2(source.Width * scale, source.Height * scale);
                origin += (size - fitted) / 2;
                size = fitted;
            }
            return new EmbeddedImage(source, new FloatBounds(origin, origin + size));
        }

        private void RenderImage(EmbeddedImage image, Matrix3x2 transform, float opacity, byte[] destination)
        {
            FloatBounds placement = image.Bounds;
            if (opacity <= 0 || placement.Width <= 0 || placement.Height <= 0 ||
                !Matrix3x2.Invert(transform, out Matrix3x2 inverse))
                return;

            FloatBounds target = BoundsOf([
                Transform(placement.Min, transform), Transform(placement.Max, transform),
                Transform(new Vector2(placement.Min.X, placement.Max.Y), transform),
                Transform(new Vector2(placement.Max.X, placement.Min.Y), transform)]);
            int left = Math.Clamp((int)MathF.Floor(target.Min.X), 0, width);
            int right = Math.Clamp((int)MathF.Ceiling(target.Max.X), 0, width);
            int top = Math.Clamp((int)MathF.Floor(target.Min.Y), 0, height);
            int bottom = Math.Clamp((int)MathF.Ceiling(target.Max.Y), 0, height);
            Charge((long)(right - left) * (bottom - top) * 4);
            BootPng source = image.Source;
            var sourceScale = new Vector2(source.Width / placement.Width, source.Height / placement.Height);
            for (int y = top; y < bottom; y++)
            {
                for (int x = left; x < right; x++)
                {
                    Vector2 sample = (Vector2.Transform(new Vector2(x + 0.5f, y + 0.5f), inverse) - placement.Min) * sourceScale;
                    if (sample.X >= 0 && sample.X < source.Width && sample.Y >= 0 && sample.Y < source.Height)
                        Blend(destination, (y * width + x) * 4, SampleImage(source, sample), opacity);
                }
            }
        }

        private List<Contour> ReadGeometry(XElement element, string kind, Matrix3x2 transform)
        {
            float x = Read("x", viewport.Width, viewport.Min.X);
            float y = Read("y", viewport.Height, viewport.Min.Y);
            switch (kind)
            {
                case "rect":
                {
                    float w = Nonnegative(Read("width", viewport.Width), "width");
                    float h = Nonnegative(Read("height", viewport.Height), "height");
                    if (w == 0 || h == 0)
                        return [];
                    float? rx = Attribute(element, "rx") is { } radiusX ? Nonnegative(Length(radiusX, viewport.Width), "rx") : null;
                    float? ry = Attribute(element, "ry") is { } radiusY ? Nonnegative(Length(radiusY, viewport.Height), "ry") : null;
                    return [RoundedRectangle(x, y, w, h, Math.Min(w / 2, rx ?? ry ?? 0), Math.Min(h / 2, ry ?? rx ?? 0))];
                }
                case "circle":
                case "ellipse":
                {
                    Vector2 center = Point("cx", "cy");
                    float rx = kind == "circle" ? Nonnegative(Read("r", MathF.Sqrt(viewport.Width * viewport.Width +
                        viewport.Height * viewport.Height) / MathF.Sqrt(2)), "r") : Nonnegative(Read("rx", viewport.Width), "rx");
                    float ry = kind == "circle" ? rx : Nonnegative(Read("ry", viewport.Height), "ry");
                    return rx > 0 && ry > 0 ? [Ellipse(center, rx, ry)] : [];
                }
                case "line":
                    return [new Contour([Point("x1", "y1"), Point("x2", "y2")], Closed: false)];
                case "polygon":
                case "polyline":
                {
                    var values = new NumberStream(Attribute(element, "points") ?? string.Empty);
                    var points = new List<Vector2>();
                    while (!values.End)
                        AddPoint(points, values.Point());
                    return points.Count >= 2 ? [new Contour(points.ToArray(), kind == "polygon")] : [];
                }
                case "path":
                    return ReadPath(Attribute(element, "d") ?? string.Empty, transform);
                default:
                    throw new FormatException($"Unsupported SVG element '{kind}'.");
            }

            float Read(string name, float basis, float offset = 0) =>
                Attribute(element, name) is { } value ? Length(value, basis, offset) : 0;
            Vector2 Point(string first, string second) =>
                new(Read(first, viewport.Width, viewport.Min.X), Read(second, viewport.Height, viewport.Min.Y));
        }

        private void RenderPaint(List<Contour> contours, Matrix3x2 transform, FloatBounds shapeBounds, Paint paint, bool evenOdd,
            float opacity, byte[] destination)
        {
            if (opacity <= 0 || contours.Count == 0)
                return;
            GradientSampler? gradient = paint.Gradient is { } id ? MakeGradient(id, transform, shapeBounds) : null;
            if (paint.Gradient is not null && gradient is null)
                return;
            var edges = new List<Edge>();
            foreach (Contour contour in contours)
            {
                Vector2[] points = contour.Points.Select(point => Transform(point, transform)).ToArray();
                for (int i = 0; i < points.Length; i++)
                {
                    Vector2 a = points[i];
                    Vector2 b = points[(i + 1) % points.Length];
                    if (a.Y != b.Y)
                        edges.Add(a.Y < b.Y ? new Edge(a, b, 1) : new Edge(b, a, -1));
                    if (edges.Count > MaximumEdges)
                        throw new FormatException($"An SVG shape may produce at most {MaximumEdges} edges.");
                }
            }
            if (edges.Count == 0)
                return;

            int top = Math.Clamp((int)MathF.Floor(edges.Min(edge => edge.Start.Y)), 0, height);
            int bottom = Math.Clamp((int)MathF.Ceiling(edges.Max(edge => edge.End.Y)), 0, height);
            int left = Math.Clamp((int)MathF.Floor(edges.Min(edge => Math.Min(edge.Start.X, edge.End.X))), 0, width);
            int right = Math.Clamp((int)MathF.Ceiling(edges.Max(edge => Math.Max(edge.Start.X, edge.End.X))), 0, width);
            if (bottom <= top || right <= left)
                return;
            Charge((long)(bottom - top) * (4 * edges.Count + right - left));

            var intervals = new List<Crossing>(edges.Count);
            for (int y = top; y < bottom; y++)
            {
                Array.Clear(coverage, left, right - left);
                SampleRow(y + 0.25f, edges, intervals, evenOdd);
                SampleRow(y + 0.75f, edges, intervals, evenOdd);
                for (int x = left; x < right; x++)
                {
                    if (coverage[x] == 0)
                        continue;
                    Rgba color = gradient?.Sample(x + 0.5f, y + 0.5f) ?? paint.Color;
                    Blend(destination, (y * width + x) * 4, color, opacity * coverage[x] / 4);
                }
            }
        }

        private void SampleRow(float y, List<Edge> edges, List<Crossing> crossings, bool evenOdd)
        {
            crossings.Clear();
            foreach (Edge edge in edges)
            {
                if (y >= edge.Start.Y && y < edge.End.Y)
                {
                    float fraction = (y - edge.Start.Y) / (edge.End.Y - edge.Start.Y);
                    crossings.Add(new Crossing(edge.Start.X + (edge.End.X - edge.Start.X) * fraction, edge.Direction));
                }
            }
            crossings.Sort(static (a, b) => a.X.CompareTo(b.X));
            int winding = 0;
            float previous = 0;
            foreach (Crossing crossing in crossings)
            {
                if (evenOdd ? (winding & 1) != 0 : winding != 0)
                    Cover(previous, crossing.X);
                winding += crossing.Direction;
                previous = crossing.X;
            }
        }

        private void Cover(float left, float right)
        {
            int start = Math.Clamp((int)MathF.Ceiling(2 * left - 0.5f), 0, 2 * width);
            int stop = Math.Clamp((int)MathF.Ceiling(2 * right - 0.5f), 0, 2 * width);
            if (start >= stop)
                return;
            if ((start & 1) != 0)
                coverage[start++ / 2]++;
            if ((stop & 1) != 0)
                coverage[--stop / 2]++;
            for (int x = start / 2; x < stop / 2; x++)
                coverage[x] += 2;
        }

        private GradientSampler? MakeGradient(string id, Matrix3x2 transform, FloatBounds shapeBounds)
        {
            if (!gradients.TryGetValue(id, out LinearGradient? gradient))
                throw new FormatException($"Unknown local paint server '#{id}'.");
            Matrix3x2 space = transform;
            if (gradient.ObjectBounds)
            {
                if (shapeBounds.Width == 0 || shapeBounds.Height == 0)
                    return null;
                space = Matrix3x2.CreateScale(shapeBounds.Width, shapeBounds.Height) *
                    Matrix3x2.CreateTranslation(shapeBounds.Min) * space;
            }
            return Matrix3x2.Invert(gradient.Transform * space, out Matrix3x2 inverse)
                ? new GradientSampler(gradient, inverse) : null;
        }

        private void Charge(long work)
        {
            rasterWork += work;
            if (rasterWork > MaximumRasterWork)
                throw new FormatException("The SVG exceeds the wallpaper drawing complexity limit.");
        }
    }

    private static List<Contour> ReadPath(string value, Matrix3x2 transform)
    {
        var numbers = new NumberStream(value);
        var contours = new List<Contour>();
        var points = new List<Vector2>();
        Vector2 cursor = default;
        char command = '\0';
        bool started = false;
        int pointCount = 0;
        while (!numbers.End)
        {
            if (numbers.Peek is >= 'A' and <= 'Z' or >= 'a' and <= 'z')
                command = numbers.Take();
            char absolute = char.ToUpperInvariant(command);
            if (absolute != 'M' && points.Count == 0)
            {
                if (!started || absolute is '\0' or 'Z')
                    throw new FormatException("An SVG path subpath must start with M or m.");
                AddPoint(points, cursor);
            }
            Vector2 origin = char.IsLower(command) ? cursor : Vector2.Zero;
            switch (absolute)
            {
                case 'M':
                    Finish(closed: false);
                    cursor = origin + numbers.Point();
                    AddPoint(points, cursor);
                    started = true;
                    command = command == 'm' ? 'l' : 'L';
                    break;
                case 'L':
                    AddPoint(points, cursor = origin + numbers.Point());
                    break;
                case 'H':
                    AddPoint(points, cursor = new Vector2(origin.X + numbers.Number(), cursor.Y));
                    break;
                case 'V':
                    AddPoint(points, cursor = new Vector2(cursor.X, origin.Y + numbers.Number()));
                    break;
                case 'C':
                {
                    Vector2 first = origin + numbers.Point();
                    Vector2 second = origin + numbers.Point();
                    Vector2 end = origin + numbers.Point();
                    FlattenCurve(points, cursor, first, second, end, transform, 0);
                    cursor = end;
                    break;
                }
                case 'Q':
                {
                    Vector2 control = origin + numbers.Point();
                    Vector2 end = origin + numbers.Point();
                    FlattenCurve(points, cursor, Vector2.Lerp(cursor, control, 2f / 3), Vector2.Lerp(end, control, 2f / 3),
                        end, transform, 0);
                    cursor = end;
                    break;
                }
                case 'Z':
                    cursor = points[0];
                    Finish(closed: true);
                    command = '\0';
                    break;
                default:
                    throw new FormatException($"Unsupported SVG path command '{command}'. Use M, L, H, V, C, Q or Z.");
            }
        }
        Finish(closed: false);
        return contours;

        void Finish(bool closed)
        {
            if (points.Count < 2)
            {
                points.Clear();
                return;
            }
            pointCount += points.Count;
            if (pointCount > MaximumVertices)
                throw new FormatException("The SVG path has too many vertices.");
            contours.Add(new Contour(points.ToArray(), closed));
            points.Clear();
        }
    }

    private static void FlattenCurve(List<Vector2> points, Vector2 start, Vector2 first, Vector2 second, Vector2 end,
        Matrix3x2 transform, int level)
    {
        Vector2 a = Transform(start, transform);
        Vector2 b = Transform(end, transform);
        if (level >= 8 || DistanceSquared(Transform(first, transform), a, b) <= 0.0625f &&
            DistanceSquared(Transform(second, transform), a, b) <= 0.0625f)
        {
            AddPoint(points, end);
            return;
        }
        Vector2 left = (start + first) / 2;
        Vector2 middle = (first + second) / 2;
        Vector2 right = (second + end) / 2;
        Vector2 leftMiddle = (left + middle) / 2;
        Vector2 rightMiddle = (middle + right) / 2;
        Vector2 split = (leftMiddle + rightMiddle) / 2;
        FlattenCurve(points, start, left, leftMiddle, split, transform, level + 1);
        FlattenCurve(points, split, rightMiddle, right, end, transform, level + 1);
    }

    private static float DistanceSquared(Vector2 point, Vector2 start, Vector2 end)
    {
        Vector2 line = end - start;
        float length = line.LengthSquared();
        float amount = length == 0 ? 0 : Math.Clamp(Vector2.Dot(point - start, line) / length, 0, 1);
        return Vector2.DistanceSquared(point, start + amount * line);
    }

    private static List<Contour> Stroke(List<Contour> paths, PaintStyle style)
    {
        var result = new List<Contour>();
        float half = style.StrokeWidth / 2;
        foreach (Contour path in paths)
        {
            Vector2[] points = path.Points;
            if (path.Closed && points.Length > 1 && points[0] == points[^1])
                points = points[..^1];
            int segments = path.Closed ? points.Length : points.Length - 1;
            for (int i = 0; i < segments; i++)
            {
                Vector2 start = points[i];
                Vector2 end = points[(i + 1) % points.Length];
                if (start == end)
                    continue;
                Vector2 direction = Vector2.Normalize(end - start);
                Vector2 normal = Normal(direction) * half;
                if (!path.Closed && style.LineCap == "square")
                {
                    if (i == 0)
                        start -= direction * half;
                    if (i == segments - 1)
                        end += direction * half;
                }
                Add(start - normal, end - normal, end + normal, start + normal);
            }

            for (int i = path.Closed ? 0 : 1; i < (path.Closed ? points.Length : points.Length - 1); i++)
            {
                Vector2 at = points[i];
                Vector2 previous = points[(i - 1 + points.Length) % points.Length];
                Vector2 next = points[(i + 1) % points.Length];
                if (previous == at || next == at)
                    continue;
                Vector2 before = Normal(Vector2.Normalize(at - previous));
                Vector2 after = Normal(Vector2.Normalize(next - at));
                float turn = Cross(before, after);
                if (Math.Abs(turn) < 0.00001f)
                    continue;
                if (style.LineJoin == "round")
                {
                    result.Add(Ellipse(at, half, half, 20));
                    continue;
                }
                float side = turn > 0 ? -1 : 1;
                Vector2 outerStart = at + before * (side * half);
                Vector2 outerEnd = at + after * (side * half);
                Vector2 miter = (before + after) * side;
                float denominator = Vector2.Dot(miter, after * side);
                if (style.LineJoin == "miter" && denominator > 0.00001f)
                {
                    Vector2 offset = miter * (half / denominator);
                    if (offset.Length() <= half * style.MiterLimit)
                    {
                        Add(at, outerStart, at + offset, outerEnd);
                        continue;
                    }
                }
                Add(at, outerStart, outerEnd);
            }
            if (!path.Closed && style.LineCap == "round" && points.Length != 0)
            {
                result.Add(Ellipse(points[0], half, half, 20));
                result.Add(Ellipse(points[^1], half, half, 20));
            }
            if (result.Count > MaximumVertices)
                throw new FormatException("The SVG stroke has too many outline segments.");
        }
        return result;

        void Add(params Vector2[] outline)
        {
            if (Cross(outline[1] - outline[0], outline[2] - outline[1]) < 0)
                Array.Reverse(outline);
            result.Add(new Contour(outline, true));
        }
    }

    private static Contour RoundedRectangle(float x, float y, float width, float height, float rx, float ry)
    {
        if (rx == 0 || ry == 0)
            return new Contour([new(x, y), new(x + width, y), new(x + width, y + height), new(x, y + height)], true);
        Vector2[] centers = [new(x + width - rx, y + ry), new(x + width - rx, y + height - ry),
            new(x + rx, y + height - ry), new(x + rx, y + ry)];
        var points = new List<Vector2>(68);
        for (int corner = 0; corner < 4; corner++)
        {
            for (int i = 0; i <= 16; i++)
                points.Add(OnEllipse(centers[corner], rx, ry, (corner - 1 + i / 16f) * (MathF.PI / 2)));
        }
        return new Contour(points.ToArray(), true);
    }

    private static Contour Ellipse(Vector2 center, float rx, float ry, int segments = 96)
    {
        var points = new Vector2[segments];
        for (int i = 0; i < segments; i++)
            points[i] = OnEllipse(center, rx, ry, MathF.Tau * i / segments);
        return new Contour(points, true);
    }

    private static Vector2 OnEllipse(Vector2 center, float rx, float ry, float angle) =>
        center + new Vector2(rx * MathF.Cos(angle), ry * MathF.Sin(angle));

    private static Vector2 Transform(Vector2 point, Matrix3x2 transform)
    {
        Vector2 result = Vector2.Transform(point, transform);
        if (!float.IsFinite(result.X) || !float.IsFinite(result.Y) ||
            Math.Abs(result.X) > MaximumCoordinate || Math.Abs(result.Y) > MaximumCoordinate)
            throw new FormatException("Transformed SVG coordinates are outside the supported range.");
        return result;
    }

    private static Vector2 Normal(Vector2 direction) => new(-direction.Y, direction.X);
    private static float Cross(Vector2 first, Vector2 second) => first.X * second.Y - first.Y * second.X;

    private static FloatBounds BoundsOf(IEnumerable<Vector2> points)
    {
        var low = new Vector2(float.PositiveInfinity);
        var high = new Vector2(float.NegativeInfinity);
        foreach (Vector2 point in points)
        {
            low = Vector2.Min(low, point);
            high = Vector2.Max(high, point);
        }
        return new FloatBounds(low, high);
    }

    private static void AddPoint(List<Vector2> points, Vector2 point)
    {
        if (points.Count >= MaximumVertices)
            throw new FormatException("The SVG path has too many vertices.");
        if (points.Count == 0 || points[^1] != point)
            points.Add(point);
    }

    private static Matrix3x2 ReadTransform(string? raw)
    {
        if (raw is null)
            return Matrix3x2.Identity;
        var numbers = new NumberStream(raw);
        var values = new List<float>(6);
        Matrix3x2 combined = Matrix3x2.Identity;
        int count = 0;
        while (!numbers.End)
        {
            if (++count > 16)
                throw new FormatException("An SVG element supports up to 16 transforms.");
            string kind = numbers.Identifier();
            numbers.Expect('(');
            values.Clear();
            while (numbers.Peek != ')' && values.Count < 6)
                values.Add(numbers.Number());
            numbers.Expect(')');
            Matrix3x2 next = (kind, values.Count) switch
            {
                ("translate", 1 or 2) => Matrix3x2.CreateTranslation(values[0], values.Count == 2 ? values[1] : 0),
                ("scale", 1 or 2) => Matrix3x2.CreateScale(values[0], values.Count == 2 ? values[1] : values[0]),
                ("rotate", 1) => Matrix3x2.CreateRotation(values[0] * MathF.PI / 180),
                ("rotate", 3) => Matrix3x2.CreateRotation(values[0] * MathF.PI / 180, new Vector2(values[1], values[2])),
                ("matrix", 6) => new Matrix3x2(values[0], values[1], values[2], values[3], values[4], values[5]),
                _ => throw new FormatException($"Unsupported SVG transform '{kind}' or invalid arguments."),
            };
            combined = next * combined;
        }
        return combined;
    }

    private static PaintStyle ReadStyle(XElement element, PaintStyle parent)
    {
        string lineCap = Attribute(element, "stroke-linecap") ?? parent.LineCap;
        string lineJoin = Attribute(element, "stroke-linejoin") ?? parent.LineJoin;
        if (lineCap is not ("butt" or "round" or "square") || lineJoin is not ("miter" or "round" or "bevel"))
            throw new FormatException("Unsupported SVG stroke line cap or join.");
        float miterLimit = Attribute(element, "stroke-miterlimit") is { } limit ? Length(limit) : parent.MiterLimit;
        if (miterLimit < 1)
            throw new FormatException("The SVG stroke miter limit must be at least one.");
        return new PaintStyle(
            ReadPaint(Attribute(element, "fill"), parent.Fill),
            ReadPaint(Attribute(element, "stroke"), parent.Stroke),
            Attribute(element, "stroke-width") is { } width ? Nonnegative(Length(width), "stroke-width") : parent.StrokeWidth,
            ReadOpacity(Attribute(element, "fill-opacity"), parent.FillOpacity),
            ReadOpacity(Attribute(element, "stroke-opacity"), parent.StrokeOpacity),
            Attribute(element, "fill-rule") switch
            {
                null => parent.EvenOdd,
                "nonzero" => false,
                "evenodd" => true,
                _ => throw new FormatException("SVG fill-rule must be nonzero or evenodd."),
            }, lineCap, lineJoin, miterLimit);
    }

    private static Paint? ReadPaint(string? text, Paint? fallback)
    {
        if (text is null)
            return fallback;
        if (text == "none")
            return null;
        if (text.StartsWith("url(", StringComparison.Ordinal))
        {
            if (!text.StartsWith("url(#", StringComparison.Ordinal) || !text.EndsWith(')') || !ValidId(text[5..^1]))
                throw new FormatException("SVG paints may reference only a local gradient (url(#id)).");
            return new Paint(default, text[5..^1]);
        }
        return new Paint(ReadColor(text), null);
    }

    private static Rgba ReadColor(string text)
    {
        if (text.StartsWith('#') && text.Length is 4 or 7 or 9 &&
            uint.TryParse(text.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint hex))
        {
            return text.Length switch
            {
                4 => new Rgba((byte)((hex >> 8) * 17), (byte)((hex >> 4 & 15) * 17), (byte)((hex & 15) * 17), 255),
                7 => new Rgba((byte)(hex >> 16), (byte)(hex >> 8), (byte)hex, 255),
                _ => new Rgba((byte)(hex >> 24), (byte)(hex >> 16), (byte)(hex >> 8), (byte)hex),
            };
        }
        return text.ToLowerInvariant() switch
        {
            "transparent" => default,
            "black" => new Rgba(0, 0, 0, 255),
            "white" => new Rgba(255, 255, 255, 255),
            "gray" or "grey" => new Rgba(128, 128, 128, 255),
            "red" => new Rgba(255, 0, 0, 255),
            "green" => new Rgba(0, 128, 0, 255),
            "blue" => new Rgba(0, 0, 255, 255),
            "yellow" => new Rgba(255, 255, 0, 255),
            "navy" => new Rgba(0, 0, 128, 255),
            "orange" => new Rgba(255, 165, 0, 255),
            _ => throw new FormatException($"Unsupported SVG color '{text}'. Use a hexadecimal color."),
        };
    }

    private static Rgba SampleImage(BootPng source, Vector2 sample)
    {
        float u = Math.Clamp(sample.X - 0.5f, 0, source.Width - 1);
        float v = Math.Clamp(sample.Y - 0.5f, 0, source.Height - 1);
        int left = (int)u;
        int top = (int)v;
        int upperLeft = (top * source.Width + left) * 4;
        float x = u - left;
        float y = v - top;
        byte[] pixels = source.Pixels;
        if (x == 0 && y == 0)
            return new Rgba(pixels[upperLeft], pixels[upperLeft + 1], pixels[upperLeft + 2], pixels[upperLeft + 3]);

        int right = Math.Min(left + 1, source.Width - 1);
        int bottom = Math.Min(top + 1, source.Height - 1);
        Span<int> offsets = stackalloc int[4]
        {
            upperLeft, (top * source.Width + right) * 4,
            (bottom * source.Width + left) * 4, (bottom * source.Width + right) * 4,
        };
        Span<float> weights = stackalloc float[4]
        {
            (1 - x) * (1 - y), x * (1 - y), (1 - x) * y, x * y,
        };
        float alpha = 0;
        float red = 0;
        float green = 0;
        float blue = 0;
        for (int i = 0; i < offsets.Length; i++)
        {
            int offset = offsets[i];
            float coverage = weights[i] * pixels[offset + 3];
            alpha += coverage;
            red += pixels[offset] * coverage;
            green += pixels[offset + 1] * coverage;
            blue += pixels[offset + 2] * coverage;
        }
        return alpha < 0.5f ? default : new Rgba(ToByte(red / alpha), ToByte(green / alpha), ToByte(blue / alpha), ToByte(alpha));
    }

    private static void Blend(byte[] target, int offset, Rgba color, float opacity)
    {
        int alpha = ToByte(color.A * opacity);
        if (alpha == 0)
            return;
        if (alpha == 255 || target[offset + 3] == 0)
        {
            target[offset] = color.R;
            target[offset + 1] = color.G;
            target[offset + 2] = color.B;
            target[offset + 3] = (byte)alpha;
            return;
        }
        int source = alpha * 255;
        int existing = target[offset + 3] * (255 - alpha);
        int total = source + existing;
        target[offset] = (byte)((color.R * source + target[offset] * existing + total / 2) / total);
        target[offset + 1] = (byte)((color.G * source + target[offset + 1] * existing + total / 2) / total);
        target[offset + 2] = (byte)((color.B * source + target[offset + 2] * existing + total / 2) / total);
        target[offset + 3] = (byte)((total + 127) / 255);
    }

    private static byte ToByte(float value) => (byte)Math.Clamp((int)MathF.Round(value), 0, 255);
    private static string? Attribute(XElement element, string name) => element.Attribute(name)?.Value.Trim();

    private static float ReadOpacity(string? value, float fallback) =>
        value is null ? fallback : Math.Clamp(Length(value, percentageBasis: 1), 0, 1);

    private static float PositiveLength(string? value, float basis)
    {
        float result = value is null ? basis : Length(value, basis);
        return result > 0 ? result : throw new FormatException("SVG viewport dimensions must be positive.");
    }

    private static float Nonnegative(float value, string name) =>
        value >= 0 ? value : throw new FormatException($"SVG {name} must be nonnegative.");

    private static float Length(string text, float percentageBasis = -1, float percentageOrigin = 0)
    {
        if (text.EndsWith('%') && percentageBasis >= 0)
            return percentageOrigin + Scalar(text.AsSpan(0, text.Length - 1)) * percentageBasis / 100;
        ReadOnlySpan<char> raw = text.AsSpan();
        if (raw.EndsWith("px", StringComparison.Ordinal))
            raw = raw[..^2];
        return Scalar(raw);
    }

    private static float Scalar(ReadOnlySpan<char> text)
    {
        if (!float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float value) ||
            !float.IsFinite(value) || Math.Abs(value) > MaximumCoordinate)
            throw new FormatException("Invalid or out-of-range SVG number.");
        return value;
    }

    private static bool ValidId(string id) => id.Length is > 0 and <= 64 &&
        id.All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '-');

    private static string ElementName(XElement element) =>
        element.Name.Namespace == SvgNamespace || element.Name.Namespace == XNamespace.None ? element.Name.LocalName :
            throw new FormatException($"Unsupported SVG element namespace '{element.Name.Namespace}'.");

    private static void CheckAttributes(XElement element, string[] allowed, bool presentation)
    {
        foreach (XAttribute attribute in element.Attributes())
        {
            if (attribute.IsNamespaceDeclaration)
                continue;
            string name = attribute.Name.LocalName;
            if (attribute.Name.Namespace != XNamespace.None ||
                !allowed.Contains(name) && name != "id" && (!presentation || !PresentationAttribute(name)))
                throw new FormatException($"Unsupported SVG attribute '{attribute.Name}' on '{element.Name.LocalName}'.");
        }
    }

    private static bool PresentationAttribute(string name) =>
        name is "fill" or "stroke" or "stroke-width" or "fill-opacity" or "stroke-opacity" or "opacity" or "fill-rule" or
            "stroke-linecap" or "stroke-linejoin" or "stroke-miterlimit" or "transform";

    private static string[] GeometryAttributes(string element) => element switch
    {
        "g" => [],
        "rect" => ["x", "y", "width", "height", "rx", "ry"],
        "circle" => ["cx", "cy", "r"],
        "ellipse" => ["cx", "cy", "rx", "ry"],
        "line" => ["x1", "y1", "x2", "y2"],
        "polyline" or "polygon" => ["points"],
        "path" => ["d"],
        "image" => ["x", "y", "width", "height", "href", "preserveAspectRatio"],
        _ => throw new FormatException($"Unsupported SVG element '{element}'."),
    };

    private readonly record struct FloatBounds(Vector2 Min, Vector2 Max)
    {
        internal float Width => Max.X - Min.X;
        internal float Height => Max.Y - Min.Y;
    }

    private sealed record Contour(Vector2[] Points, bool Closed);
    private sealed record EmbeddedImage(BootPng Source, FloatBounds Bounds);
    private readonly record struct Edge(Vector2 Start, Vector2 End, int Direction);
    private readonly record struct Crossing(float X, int Direction);
    private readonly record struct Rgba(byte R, byte G, byte B, byte A);
    private readonly record struct Stop(float Offset, Rgba Color);
    private readonly record struct Paint(Rgba Color, string? Gradient);

    private sealed record PaintStyle(Paint? Fill, Paint? Stroke, float StrokeWidth, float FillOpacity, float StrokeOpacity,
        bool EvenOdd, string LineCap, string LineJoin, float MiterLimit)
    {
        internal static PaintStyle Default { get; } = new(new Paint(new Rgba(0, 0, 0, 255), null), null, 1, 1, 1, false, "butt", "miter", 4);
    }

    private sealed record LinearGradient(Vector2 Start, Vector2 Delta, bool ObjectBounds, Matrix3x2 Transform, Stop[] Stops);

    private sealed class GradientSampler(LinearGradient gradient, Matrix3x2 inverse)
    {
        private readonly float lengthSquared = gradient.Delta.LengthSquared();

        internal Rgba Sample(float x, float y)
        {
            Stop[] stops = gradient.Stops;
            if (lengthSquared <= 0)
                return stops[^1].Color;
            Vector2 point = Vector2.Transform(new Vector2(x, y), inverse) - gradient.Start;
            float offset = Vector2.Dot(point, gradient.Delta) / lengthSquared;
            if (offset < stops[0].Offset)
                return stops[0].Color;
            for (int i = 1; i < stops.Length; i++)
            {
                if (offset >= stops[i].Offset)
                    continue;
                Stop first = stops[i - 1];
                Stop second = stops[i];
                float weight = (offset - first.Offset) / (second.Offset - first.Offset);
                return new Rgba(Mix(first.Color.R, second.Color.R), Mix(first.Color.G, second.Color.G),
                    Mix(first.Color.B, second.Color.B), Mix(first.Color.A, second.Color.A));
                byte Mix(byte a, byte b) => ToByte(a + weight * (b - a));
            }
            return stops[^1].Color;
        }
    }

    private sealed class NumberStream(string text)
    {
        private int index;

        internal char Peek
        {
            get
            {
                while (index < text.Length && (char.IsWhiteSpace(text[index]) || text[index] == ','))
                    index++;
                return index < text.Length ? text[index] : '\0';
            }
        }

        internal bool End => Peek == '\0';
        internal char Take() { char value = Peek; index++; return value; }
        internal Vector2 Point() => new(Number(), Number());

        internal float Number()
        {
            _ = Peek;
            int start = index;
            if (index < text.Length && text[index] is '+' or '-')
                index++;
            ReadDigits();
            if (index < text.Length && text[index] == '.')
            {
                index++;
                ReadDigits();
            }
            if (index < text.Length && text[index] is 'e' or 'E')
            {
                index++;
                if (index < text.Length && text[index] is '+' or '-')
                    index++;
                ReadDigits();
            }
            return Scalar(text.AsSpan(start, index - start));
        }

        internal string Identifier()
        {
            _ = Peek;
            int start = index;
            while (index < text.Length && char.IsAsciiLetter(text[index]))
                index++;
            return text[start..index];
        }

        internal void Expect(char expected)
        {
            if (Take() != expected)
                throw new FormatException($"Expected '{expected}' in SVG data.");
        }

        internal void RequireEnd()
        {
            if (!End)
                throw new FormatException("Unexpected additional SVG coordinates.");
        }

        private void ReadDigits()
        {
            while (index < text.Length && char.IsAsciiDigit(text[index]))
                index++;
        }
    }
}
