using BrewAndBite.Web.Models;

namespace BrewAndBite.Web.Services;

public sealed record ProductPhoto(string Type, byte[] Bytes);

public static class ImageUpload
{
    public static async Task<ProductPhoto?> Read(IFormFile? file,CancellationToken cancellation)
    {
        if(file is null || file.Length==0) return null;
        if(file.Length>2_000_000) throw new CafeException("Choose a picture smaller than 2 MB.");
        using var buffer=new MemoryStream((int)file.Length);
        await file.CopyToAsync(buffer,cancellation);
        var bytes=buffer.ToArray();
        if(bytes.Length>=24 && bytes.AsSpan(0,8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10}) &&
            bytes.AsSpan(12,4).SequenceEqual("IHDR"u8)) return new("image/png",bytes);
        if(bytes.Length>=12 && bytes[0]==255 && bytes[1]==216 && bytes[2]==255 && bytes[^2]==255 && bytes[^1]==217)
            return new("image/jpeg",bytes);
        throw new CafeException("Upload a JPEG or PNG image.");
    }
}
