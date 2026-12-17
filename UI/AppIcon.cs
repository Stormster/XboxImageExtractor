using System.Drawing;
using System.Reflection;

namespace XboxImageExtractor.UI
{
    // The app's own icon (app.ico, embedded), for the window and taskbar
    internal static class AppIcon
    {
        public static Icon? Load()
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("AppIcon.ico");
            return stream == null ? null : new Icon(stream);
        }
    }
}
