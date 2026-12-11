using System;
using System.ComponentModel;
using System.Reflection;

namespace SqlLinqer.Extensions.EnumExtensions
{
    /// <summary>
    /// A set of enum extensions
    /// </summary>
    public static class EnumExtensions
    {
        /// <summary>
        /// Returns the string value of the <see cref="DescriptionAttribute"/> on that enum value
        /// </summary>
        /// <param name="value">The current enum value</param>
        public static string GetDescription(this Enum value)
        {
            FieldInfo member = value.GetType().GetField(value.ToString());
            var attr = member.GetCustomAttribute<DescriptionAttribute>();
            return attr?.Description ?? value.ToString();
        }

        /// <summary>
        /// Renders a sort direction that places NULL before every value when ascending and after
        /// every value when descending, as SQL Server, MySQL and SQLite do. PostgreSQL and DuckDB
        /// sort NULL the other way unless told.
        /// </summary>
        internal static string Render(this SqlDir dir, DbFlavor flavor)
        {
            string direction = dir.GetDescription();
            switch (flavor)
            {
                case DbFlavor.PostgreSql:
                case DbFlavor.DuckDb:
                    return direction + (dir == SqlDir.DESC ? " NULLS LAST" : " NULLS FIRST");
                default:
                    return direction;
            }
        }
    }
}
