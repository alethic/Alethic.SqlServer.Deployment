using System;

namespace Alethic.SqlServer.Deployment
{

    /// <summary>
    /// Describes the desired configuration of a job schedule, in SQL Server Agent's own values.
    /// </summary>
    public class SqlDeploymentJobScheduleConfig
    {

        /// <summary>
        /// Initializes a new instance.
        /// </summary>
        public SqlDeploymentJobScheduleConfig(string name, bool enabled, int frequencyType, int frequencyInterval, int frequencyRecurrenceFactor, int frequencySubdayType, int frequencySubdayInterval, int activeStartTime, int activeEndTime)
        {
            Name = name ?? throw new ArgumentNullException(nameof(name));
            Enabled = enabled;
            FrequencyType = frequencyType;
            FrequencyInterval = frequencyInterval;
            FrequencyRecurrenceFactor = frequencyRecurrenceFactor;
            FrequencySubdayType = frequencySubdayType;
            FrequencySubdayInterval = frequencySubdayInterval;
            ActiveStartTime = activeStartTime;
            ActiveEndTime = activeEndTime;
        }

        /// <summary>
        /// Gets the name of the schedule.
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// Gets whether the schedule is enabled.
        /// </summary>
        public bool Enabled { get; }

        /// <summary>
        /// Gets how often it runs: 4 daily, 8 weekly or 16 monthly.
        /// </summary>
        public int FrequencyType { get; }

        /// <summary>
        /// Gets the days it runs on: a bit for each day of the week, or the day of the month.
        /// </summary>
        public int FrequencyInterval { get; }

        /// <summary>
        /// Gets the weeks or months between runs; 0 for a daily schedule.
        /// </summary>
        public int FrequencyRecurrenceFactor { get; }

        /// <summary>
        /// Gets the unit it repeats at within a day: 1 not at all, 2 seconds, 4 minutes or 8 hours.
        /// </summary>
        public int FrequencySubdayType { get; }

        /// <summary>
        /// Gets how many of that unit are between runs.
        /// </summary>
        public int FrequencySubdayInterval { get; }

        /// <summary>
        /// Gets the time of day it first runs, as hhmmss.
        /// </summary>
        public int ActiveStartTime { get; }

        /// <summary>
        /// Gets the time of day it stops repeating, as hhmmss.
        /// </summary>
        public int ActiveEndTime { get; }

    }

}
