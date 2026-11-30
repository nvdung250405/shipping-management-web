using System.Collections.Concurrent;
using System.ComponentModel.DataAnnotations;
using System.Reflection;

namespace BTLWebVanChuyen.Utility
{
    public static class EnumExtensions
    {
        private static readonly ConcurrentDictionary<Enum, string> DisplayNameCache = new();

        public static string GetDisplayName(this Enum? enumValue)
        {
            if (enumValue == null)
                return string.Empty;

            return DisplayNameCache.GetOrAdd(enumValue, static value =>
            {
                var name = value.ToString();
                var fieldInfo = value.GetType().GetField(name);
                if (fieldInfo == null)
                    return name;

                var displayAttribute = fieldInfo.GetCustomAttribute<DisplayAttribute>();
                return displayAttribute?.GetName() ?? name;
            });
        }
    }
}
