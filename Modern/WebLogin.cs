namespace GalleryWatch;

internal sealed record WebLogin(string User, string Authorization, string Encrypted)
{
    static byte[] Context(string user, int port) =>
        Encoding.UTF8.GetBytes($"GalleryWatch/BitComet/127.0.0.1:{port}/{user}");

    public static string Protect(string user, int port, string password)
    {
        if (port is < 1 or > 65535 || string.IsNullOrWhiteSpace(user))
            throw new ArgumentException("保存密码前请填写 WebUI 用户名和端口。");
        var data = Encoding.UTF8.GetBytes(password);
        try
        {
            return Convert.ToBase64String(ProtectedData.Protect(data, Context(user,port), DataProtectionScope.CurrentUser));
        }
        finally { CryptographicOperations.ZeroMemory(data); }
    }

    static string Header(string user, byte[] password)
    {
        var prefix = Encoding.UTF8.GetBytes(user + ":");
        var data = new byte[prefix.Length+password.Length];
        try
        {
            prefix.CopyTo(data,0);
            password.CopyTo(data,prefix.Length);
            return "Basic " + Convert.ToBase64String(data);
        }
        finally { CryptographicOperations.ZeroMemory(data); }
    }

    public static WebLogin FromInput(string user, int port, string password, bool remember)
    {
        if (string.IsNullOrWhiteSpace(user) || user.IndexOfAny(new[]{':','\r','\n'})>=0)
            throw new ArgumentException("WebUI 用户名格式不正确。");
        var bytes = Encoding.UTF8.GetBytes(password);
        try { return new(user, Header(user, bytes), remember ? Protect(user,port,password) : null); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    public static WebLogin ReadSaved(Options o)
    {
        if (string.IsNullOrEmpty(o.WebUISecret)) return null;
        try
        {
            var data=ProtectedData.Unprotect(Convert.FromBase64String(o.WebUISecret), Context(o.User,o.Port),DataProtectionScope.CurrentUser);
            try { return new(o.User,Header(o.User,data),null); }
            finally { CryptographicOperations.ZeroMemory(data); }
        }
        catch (Exception ex) when(ex is CryptographicException or FormatException) { return null; }
    }
    public override string ToString() => "BitComet WebUI";
}
