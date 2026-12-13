using System.Buffers.Binary;
using System.Text;
using ImageMagick;
using Orbita.Files.Domain;
using Orbita.SharedKernel;

namespace Orbita.Files.Infrastructure;

// A single HEVC picture in an ISO base media image file. FFmpeg creates
// the decoder configuration and length-prefixed sample in a temporary MP4.
internal static class HeicExporter
{
    public static async Task<ActionResult> ExportAsync(ActionRequest request, CancellationToken token)
    {
        using var work = new ConversionWork();
        var input = work.PathFor("source.png");
        var (width, height) = await Task.Run(() =>
        {
            using var image = AdvancedImageCodec.Read(request.File);
            AdvancedImageCodec.Prepare(image);
            AdvancedImageCodec.PrepareJpeg(image);
            image.Write(input, MagickFormat.Png);
            return (image.Width, image.Height);
        }, token);
        var movie = work.PathFor("frame.mp4");
        await work.RunAsync(MediaConversions.FindFfmpeg(), ["-nostdin", "-loglevel", "error", "-protocol_whitelist", "file",
            "-i", input, "-frames:v", "1", "-vf", "pad=max(64\\,ceil(iw/2)*2):max(64\\,ceil(ih/2)*2)",
            "-pix_fmt", "yuv420p", "-c:v", "libx265", "-crf", "18", "-tag:v", "hvc1", "-x265-params",
            "log-level=error:pools=2", movie], "ErrorHeic", token);
        var output = work.PathFor("result.heic");
        await Task.Run(() =>
        {
            var data = File.ReadAllBytes(movie);
            var sample = Payload(data, "mdat"u8).ToArray();
            var track = Payload(Payload(data, "moov"u8), "trak"u8);
            var media = Payload(Payload(track, "mdia"u8), "minf"u8);
            var descriptions = Payload(Payload(media, "stbl"u8), "stsd"u8);
            // Skip the full-box header and count, then the visual sample entry fields.
            if (descriptions.Length < 8) throw new DomainException("ErrorHeic");
            var visual = Payload(descriptions[8..], "hvc1"u8);
            if (visual.Length < 78) throw new DomainException("ErrorHeic");
            var config = Payload(visual[78..], "hvcC"u8).ToArray();
            var brand = Box("ftyp", "heic"u8.ToArray(), U32(0), "mif1heic"u8.ToArray());
            var meta = Metadata(config, width, height, 0, sample.Length);
            meta = Metadata(config, width, height, brand.Length + meta.Length + 8, sample.Length);
            using (var stream = File.Create(output))
            {
                stream.Write(brand);
                stream.Write(meta);
                stream.Write(Box("mdat", sample));
            }
            using var check = new MagickImage(output);
            if (check.Width != width || check.Height != height) throw new DomainException("ErrorHeic");
        }, token);
        return await work.PublishAsync(request, [output], token);
    }

    private static byte[] Metadata(byte[] config, uint w, uint h, int offset, int length)
    {
        var handler = Box("hdlr", U32(0), U32(0), "pict"u8.ToArray(), new byte[13]);
        var location = Box("iloc", U32(0), [0x44, 0, 0, 1, 0, 1, 0, 0, 0, 1], U32((uint)offset), U32((uint)length));
        var info = Box("iinf", U32(0), [0, 1], Box("infe", [2, 0, 0, 0, 0, 1, 0, 0], "hvc1"u8.ToArray(), [0]));
        var width = Math.Max(64u, w + w % 2);
        var height = Math.Max(64u, h + h % 2);
        var crop = width != w || height != h;
        var aperture = crop ? Box("clap", U32(w), U32(1), U32(h), U32(1), U32(unchecked(w - width)), U32(2),
            U32(unchecked(h - height)), U32(2)) : Array.Empty<byte>();
        var properties = Box("ipco", Box("hvcC", config), Box("ispe", U32(0), U32(width), U32(height)),
            Box("pixi", U32(0), [3, 8, 8, 8]), aperture);
        var associations = Box("ipma", U32(0), U32(1), [0, 1], crop ? [4, 0x81, 2, 3, 0x84] : [3, 0x81, 2, 3]);
        return Box("meta", U32(0), handler, Box("pitm", U32(0), [0, 1]), location, info, Box("iprp", properties, associations));
    }

    private static ReadOnlySpan<byte> Payload(ReadOnlySpan<byte> data, ReadOnlySpan<byte> type)
    {
        while (data.Length >= 8)
        {
            var size = BinaryPrimitives.ReadInt32BigEndian(data);
            if (size < 8 || size > data.Length) break;
            if (data.Slice(4, 4).SequenceEqual(type)) return data[8..size];
            data = data[size..];
        }
        throw new DomainException("ErrorHeic");
    }

    private static byte[] Box(string type, params byte[][] parts)
    {
        using var stream = new MemoryStream();
        stream.Write(U32((uint)(8 + parts.Sum(part => part.Length))));
        stream.Write(Encoding.ASCII.GetBytes(type));
        foreach (var part in parts) stream.Write(part);
        return stream.ToArray();
    }

    private static byte[] U32(uint value)
    {
        var result = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(result, value);
        return result;
    }
}
