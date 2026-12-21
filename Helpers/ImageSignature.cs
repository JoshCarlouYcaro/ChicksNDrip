namespace ChicksNDrip.Helpers;

/// <summary>Checks the first bytes of an upload so a renamed non-image file is rejected.</summary>
public static class ImageSignature
{
    public static bool LooksLikeImage(IFormFile file, string extension)
    {
        var header = new byte[12];
        int read;
        using (var s = file.OpenReadStream()) read = s.Read(header, 0, header.Length);
        if (read < 12) return false;

        bool jpeg = header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF;
        bool png = header[0] == 0x89 && header[1] == 0x50 && header[2] == 0x4E && header[3] == 0x47;
        bool webp = header[0] == 'R' && header[1] == 'I' && header[2] == 'F' && header[3] == 'F'
                 && header[8] == 'W' && header[9] == 'E' && header[10] == 'B' && header[11] == 'P';

        return extension switch
        {
            ".jpg" or ".jpeg" => jpeg,
            ".png" => png,
            ".webp" => webp,
            _ => false
        };
    }
}
