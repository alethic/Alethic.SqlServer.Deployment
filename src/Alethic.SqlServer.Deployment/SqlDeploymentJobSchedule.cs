using System;
using System.Globalization;

namespace Alethic.SqlServer.Deployment
{

    /// <summary>
    /// Describes a schedule of a SQL Server Agent job: every day, on days of the week, or on a day of
    /// the month; at a time, or repeatedly from it.
    /// </summary>
    public class SqlDeploymentJobSchedule
    {

        /// <summary>
        /// Gets or sets the name of the schedule.
        /// </summary>
        public SqlDeploymentExpression? Name { get; set; }

        /// <summary>
        /// Gets or sets the days of the week it runs on, by their English names, separated by spaces or
        /// commas. When this and <see cref="DayOfMonth"/> are absent it runs every day.
        /// </summary>
        public SqlDeploymentExpression? Days { get; set; }

        /// <summary>
        /// Gets or sets the day of the month it runs on, 1 to 31.
        /// </summary>
        public SqlDeploymentExpression? DayOfMonth { get; set; }

        /// <summary>
        /// Gets or sets the time of day it runs, or first runs, in the server's time zone. The default is
        /// midnight.
        /// </summary>
        public SqlDeploymentExpression? Time { get; set; }

        /// <summary>
        /// Gets or sets how long after each run it runs again that day, such as '00:15'. When absent it
        /// runs once.
        /// </summary>
        public SqlDeploymentExpression? Every { get; set; }

        /// <summary>
        /// Gets or sets the time of day after which it no longer repeats. The default is the end of the day.
        /// </summary>
        public SqlDeploymentExpression? Until { get; set; }

        /// <summary>
        /// Gets or sets whether the schedule is enabled. The default is <c>true</c>.
        /// </summary>
        public SqlDeploymentExpression? Enabled { get; set; }

        /// <summary>
        /// Resolves the configuration of the schedule.
        /// </summary>
        /// <param name="context"></param>
        /// <param name="job"></param>
        /// <returns></returns>
        internal SqlDeploymentJobScheduleConfig Compile(SqlDeploymentCompileContext context, string job)
        {
            var name = Name?.Expand(context);
            if (string.IsNullOrEmpty(name))
                throw new SqlDeploymentException($"A schedule of job '{job}' has no Name.");

            var days = SqlDeploymentJob.NullIfEmpty(Days?.Expand(context));
            var dayOfMonth = SqlDeploymentJob.NullIfEmpty(DayOfMonth?.Expand(context));
            if (days != null && dayOfMonth != null)
                throw Invalid("has both Days and DayOfMonth; it can have one of them.");

            // daily, unless days say weekly or monthly
            var (type, interval, recurrence) = (4, 1, 0);
            if (days != null)
                (type, interval, recurrence) = (8, ParseDays(days), 1);
            else if (dayOfMonth != null)
                (type, interval, recurrence) = (16, ParseDayOfMonth(dayOfMonth), 1);

            var start = ParseTime(Time, nameof(Time)) ?? TimeSpan.Zero;
            var every = ParseTime(Every, nameof(Every));
            var until = ParseTime(Until, nameof(Until));
            if (until != null && every == null)
                throw Invalid("has Until without Every.");

            var (subdayType, subdayInterval) = every is TimeSpan e ? GetSubday(e) : (1, 0);

            return new SqlDeploymentJobScheduleConfig(
                name,
                SqlDeploymentJob.ExpandBoolean(Enabled, context, true),
                type,
                interval,
                recurrence,
                subdayType,
                subdayInterval,
                ToAgentTime(start),
                until is TimeSpan u ? ToAgentTime(u) : 235959);

            SqlDeploymentException Invalid(string message)
            {
                return new SqlDeploymentException($"Schedule '{name}' of job '{job}' {message}");
            }

            // a bit for each day, Sunday the first
            int ParseDays(string value)
            {
                var mask = 0;
                foreach (var day in value.Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries))
                    mask |= char.IsLetter(day[0]) && Enum.TryParse<DayOfWeek>(day, true, out var d) ? 1 << (int)d : throw Invalid($"has day '{day}', which is not a day of the week.");

                return mask;
            }

            int ParseDayOfMonth(string value)
            {
                return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var i) && i is >= 1 and <= 31 ? i : throw Invalid($"has DayOfMonth '{value}'; it must be 1 to 31.");
            }

            TimeSpan? ParseTime(SqlDeploymentExpression? expression, string attribute)
            {
                var value = expression?.Expand(context);
                if (string.IsNullOrEmpty(value))
                    return null;

                return TimeSpan.TryParseExact(value, new[] { @"h\:mm", @"h\:mm\:ss" }, CultureInfo.InvariantCulture, out var t) ? t : throw Invalid($"has {attribute} '{value}'; it must be hours and minutes, such as '05:00'.");
            }

            // the largest unit that divides it, as SQL Server Agent counts one unit up to 100 of it
            (int Type, int Interval) GetSubday(TimeSpan value)
            {
                var seconds = (int)value.TotalSeconds;
                var (subday, count) = seconds % 3600 == 0 ? (8, seconds / 3600) : seconds % 60 == 0 ? (4, seconds / 60) : (2, seconds);
                if (count < 1 || count > 100 || subday == 2 && count < 10)
                    throw Invalid($"has Every '{value}', which SQL Server Agent cannot repeat at: it takes 1 to 100 hours or minutes, or 10 to 100 seconds.");

                return (subday, count);
            }
        }

        /// <summary>
        /// Returns a time of day as SQL Server Agent keeps it: the digits of hhmmss as a number.
        /// </summary>
        /// <param name="value"></param>
        /// <returns></returns>
        static int ToAgentTime(TimeSpan value)
        {
            return value.Hours * 10000 + value.Minutes * 100 + value.Seconds;
        }

    }

}
