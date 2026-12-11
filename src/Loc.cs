namespace SmartStash
{
    internal static class Loc
    {
        internal static string Get(string key, params object[] args)
        {
            return ModHelper.GetLocalized(Core.Id, key, args);
        }
    }
}
