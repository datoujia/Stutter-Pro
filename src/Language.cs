namespace StutterPro
{
    internal static class L
    {
        internal static bool IsEnglish { get { return GlobalSettings.English; } }

        internal static string T(string chinese, string english)
        {
            return IsEnglish ? english : chinese;
        }
    }
}
