using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Alethic.SqlServer.Deployment.Internal;

using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;

namespace Alethic.SqlServer.Deployment
{

    /// <summary>
    /// Ensures a SQL Server Agent job exists as described. A job that matches is not touched; one that
    /// differs is changed in place, so it keeps its history.
    /// </summary>
    public class SqlDeploymentJobAction : SqlDeploymentAction
    {

        /// <summary>
        /// Initializes a new instance.
        /// </summary>
        /// <param name="instance"></param>
        /// <param name="name"></param>
        /// <param name="category"></param>
        /// <param name="description"></param>
        /// <param name="owner"></param>
        /// <param name="enabled"></param>
        /// <param name="steps"></param>
        /// <param name="schedules"></param>
        public SqlDeploymentJobAction(SqlInstance instance, string name, string category, string description, string owner, bool enabled, IReadOnlyList<SqlDeploymentJobStepConfig> steps, IReadOnlyList<SqlDeploymentJobScheduleConfig> schedules) :
            base(instance)
        {
            if (string.IsNullOrEmpty(name))
                throw new ArgumentException("A job needs a name.", nameof(name));
            if (string.IsNullOrEmpty(category))
                throw new ArgumentException("A job needs a category.", nameof(category));

            Name = name;
            Category = category;
            Description = description;
            Owner = owner;
            Enabled = enabled;
            Steps = steps ?? throw new ArgumentNullException(nameof(steps));
            Schedules = schedules ?? throw new ArgumentNullException(nameof(schedules));
        }

        /// <summary>
        /// Gets the name of the job.
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// Gets the category the job is kept in.
        /// </summary>
        public string Category { get; }

        /// <summary>
        /// Gets the description of the job; null to leave it alone.
        /// </summary>
        public string Description { get; }

        /// <summary>
        /// Gets the login that owns the job; null to leave it alone.
        /// </summary>
        public string Owner { get; }

        /// <summary>
        /// Gets whether the job is enabled.
        /// </summary>
        public bool Enabled { get; }

        /// <summary>
        /// Gets the steps of the job, in order.
        /// </summary>
        public IReadOnlyList<SqlDeploymentJobStepConfig> Steps { get; }

        /// <summary>
        /// Gets the schedules of the job.
        /// </summary>
        public IReadOnlyList<SqlDeploymentJobScheduleConfig> Schedules { get; }

        /// <inheritdoc />
        public override bool SupportsDryRun => true;

        /// <summary>
        /// Applies the step to the instance.
        /// </summary>
        /// <param name="context"></param>
        /// <param name="cancellationToken"></param>
        /// <returns></returns>
        public override async Task ExecuteAsync(SqlDeploymentExecuteContext context, CancellationToken cancellationToken = default)
        {
            using var cnn = await OpenConnectionAsync(cancellationToken);

            // a built-in category holds jobs that are not the manifest's, so it is refused before any
            // job is put in it
            if (await SqlAgentJobs.IsBuiltInCategoryAsync(cnn, Category, cancellationToken))
            {
                SqlAgentJobs.Fail(context, $"Job category '{Category}' is SQL Server's own; jobs need a category of their own.");
                return;
            }

            var t = await cnn.LoadDataTableAsync($@"
                SELECT      j.job_id,
                            CONVERT(int, j.enabled)                         AS enabled,
                            ISNULL(j.description, N'')                      AS description,
                            ISNULL(SUSER_SNAME(j.owner_sid), N'')           AS owner,
                            ISNULL(c.name, N'')                             AS category,
                            j.start_step_id
                FROM        msdb.dbo.sysjobs j
                LEFT JOIN   msdb.dbo.syscategories c
                    ON      c.category_id = j.category_id
                WHERE       j.name = {Name}
                    AND     j.originating_server_id = 0", cancellationToken: cancellationToken);

            if (t.Rows.Count == 0)
            {
                if (context.DryRun)
                {
                    context.Logger.LogInformation("Dry run: would create job {Name}.", Name);
                    return;
                }

                using (var tx = cnn.BeginTransaction())
                {
                    await EnsureCategoryAsync(cnn, tx, cancellationToken);

                    var id = (Guid)await cnn.ExecuteScalarAsync($@"
                        DECLARE @job_id uniqueidentifier;
                        EXEC msdb.dbo.sp_add_job @job_name = {Name}, @enabled = {(Enabled ? 1 : 0)}, @category_name = {Category}, @job_id = @job_id OUTPUT;
                        SELECT @job_id;", tx, cancellationToken);

                    await SetDescriptionAndOwnerAsync(cnn, tx, id, cancellationToken);
                    await AddStepsAsync(cnn, tx, id, cancellationToken);
                    await AddSchedulesAsync(cnn, tx, id, cancellationToken);

                    // targets the local server, without which the job never runs
                    await cnn.ExecuteNonQueryAsync($@"EXEC msdb.dbo.sp_add_jobserver @job_id = {id}, @server_name = N'(LOCAL)';", tx, cancellationToken);
                    tx.Commit();
                }

                context.Logger.LogInformation("Created job {Name}.", Name);
                return;
            }

            var job = t.Rows[0];
            var jobId = (Guid)job["job_id"];

            var properties = new List<string>();
            if (Equal((string)job["category"], Category) == false)
                properties.Add("category");
            if ((int)job["enabled"] != (Enabled ? 1 : 0))
                properties.Add("enabled");
            if (Description != null && (string)job["description"] != Description)
                properties.Add("description");
            if (Owner != null && Equal((string)job["owner"], Owner) == false)
                properties.Add("owner");

            var steps = await StepsMatchAsync(cnn, jobId, cancellationToken) == false || (int)job["start_step_id"] != 1;
            var schedules = await SchedulesMatchAsync(cnn, jobId, cancellationToken) == false;
            var isLocal = await cnn.ExecuteScalarAsync($"SELECT COUNT(*) FROM msdb.dbo.sysjobservers WHERE job_id = {jobId} AND server_id = 0", cancellationToken: cancellationToken) is int and > 0;

            var differences = properties.ToList();
            if (steps)
                differences.Add("steps");
            if (schedules)
                differences.Add("schedules");
            if (isLocal == false)
                differences.Add("target server");

            if (differences.Count == 0)
            {
                context.Logger.LogInformation("Job {Name} matches.", Name);
                return;
            }

            if (context.DryRun)
            {
                context.Logger.LogInformation("Dry run: would change job {Name}: {Differences}.", Name, string.Join(", ", differences));
                return;
            }

            // all or nothing, so a job is never left without its steps
            using (var tx = cnn.BeginTransaction())
            {
                await EnsureCategoryAsync(cnn, tx, cancellationToken);

                if (properties.Count > 0)
                {
                    await cnn.ExecuteNonQueryAsync($@"EXEC msdb.dbo.sp_update_job @job_id = {jobId}, @enabled = {(Enabled ? 1 : 0)}, @category_name = {Category};", tx, cancellationToken);
                    await SetDescriptionAndOwnerAsync(cnn, tx, jobId, cancellationToken);
                }

                if (steps)
                {
                    await cnn.ExecuteNonQueryAsync($@"
                        IF EXISTS (SELECT * FROM msdb.dbo.sysjobsteps WHERE job_id = {jobId})
                            EXEC msdb.dbo.sp_delete_jobstep @job_id = {jobId}, @step_id = 0;", tx, cancellationToken);
                    await AddStepsAsync(cnn, tx, jobId, cancellationToken);
                }

                if (schedules)
                {
                    // a schedule shared with another job stays with that one
                    var s = await cnn.LoadDataTableAsync($@"SELECT schedule_id FROM msdb.dbo.sysjobschedules WHERE job_id = {jobId}", tx, cancellationToken);
                    foreach (DataRow row in s.Rows)
                        await cnn.ExecuteNonQueryAsync($@"EXEC msdb.dbo.sp_detach_schedule @job_id = {jobId}, @schedule_id = {(int)row["schedule_id"]}, @delete_unused_schedule = 1;", tx, cancellationToken);

                    await AddSchedulesAsync(cnn, tx, jobId, cancellationToken);
                }

                if (isLocal == false)
                    await cnn.ExecuteNonQueryAsync($@"EXEC msdb.dbo.sp_add_jobserver @job_id = {jobId}, @server_name = N'(LOCAL)';", tx, cancellationToken);

                tx.Commit();
            }

            context.Logger.LogInformation("Changed job {Name}: {Differences}.", Name, string.Join(", ", differences));
        }

        /// <summary>
        /// Creates the job category when it does not exist.
        /// </summary>
        Task EnsureCategoryAsync(SqlConnection cnn, SqlTransaction tx, CancellationToken cancellationToken)
        {
            return cnn.ExecuteNonQueryAsync($@"
                IF NOT EXISTS (SELECT * FROM msdb.dbo.syscategories WITH (UPDLOCK, HOLDLOCK) WHERE category_class = 1 AND name = {Category})
                    EXEC msdb.dbo.sp_add_category @class = 'JOB', @type = 'LOCAL', @name = {Category};", tx, cancellationToken);
        }

        /// <summary>
        /// Sets the description and the owner that are given.
        /// </summary>
        async Task SetDescriptionAndOwnerAsync(SqlConnection cnn, SqlTransaction tx, Guid jobId, CancellationToken cancellationToken)
        {
            if (Description != null)
                await cnn.ExecuteNonQueryAsync($@"EXEC msdb.dbo.sp_update_job @job_id = {jobId}, @description = {Description};", tx, cancellationToken);
            if (Owner != null)
                await cnn.ExecuteNonQueryAsync($@"EXEC msdb.dbo.sp_update_job @job_id = {jobId}, @owner_login_name = {Owner};", tx, cancellationToken);
        }

        /// <summary>
        /// Adds the steps to a job that has none, and starts it at the first.
        /// </summary>
        async Task AddStepsAsync(SqlConnection cnn, SqlTransaction tx, Guid jobId, CancellationToken cancellationToken)
        {
            foreach (var step in Steps)
            {
                if (step.Database != null)
                    await cnn.ExecuteNonQueryAsync($@"
                        EXEC msdb.dbo.sp_add_jobstep @job_id = {jobId}, @step_name = {step.Name}, @subsystem = {step.Subsystem}, @command = {step.Command}, @database_name = {step.Database},
                            @on_success_action = {(int)step.OnSuccess}, @on_fail_action = {(int)step.OnFailure}, @retry_attempts = {step.RetryAttempts}, @retry_interval = {step.RetryInterval};", tx, cancellationToken);
                else
                    await cnn.ExecuteNonQueryAsync($@"
                        EXEC msdb.dbo.sp_add_jobstep @job_id = {jobId}, @step_name = {step.Name}, @subsystem = {step.Subsystem}, @command = {step.Command},
                            @on_success_action = {(int)step.OnSuccess}, @on_fail_action = {(int)step.OnFailure}, @retry_attempts = {step.RetryAttempts}, @retry_interval = {step.RetryInterval};", tx, cancellationToken);
            }

            await cnn.ExecuteNonQueryAsync($@"EXEC msdb.dbo.sp_update_job @job_id = {jobId}, @start_step_id = 1;", tx, cancellationToken);
        }

        /// <summary>
        /// Adds the schedules to the job.
        /// </summary>
        async Task AddSchedulesAsync(SqlConnection cnn, SqlTransaction tx, Guid jobId, CancellationToken cancellationToken)
        {
            foreach (var s in Schedules)
                await cnn.ExecuteNonQueryAsync($@"
                    EXEC msdb.dbo.sp_add_jobschedule @job_id = {jobId}, @name = {s.Name}, @enabled = {(s.Enabled ? 1 : 0)}, @freq_type = {s.FrequencyType}, @freq_interval = {s.FrequencyInterval},
                        @freq_subday_type = {s.FrequencySubdayType}, @freq_subday_interval = {s.FrequencySubdayInterval}, @freq_recurrence_factor = {s.FrequencyRecurrenceFactor},
                        @active_start_time = {s.ActiveStartTime}, @active_end_time = {s.ActiveEndTime};", tx, cancellationToken);
        }

        /// <summary>
        /// Returns <c>true</c> if the job has the steps described, in order.
        /// </summary>
        async Task<bool> StepsMatchAsync(SqlConnection cnn, Guid jobId, CancellationToken cancellationToken)
        {
            var t = await cnn.LoadDataTableAsync($@"
                SELECT      step_name,
                            subsystem,
                            ISNULL(command, N'')                            AS command,
                            ISNULL(database_name, N'')                      AS database_name,
                            CONVERT(int, on_success_action)                 AS on_success_action,
                            CONVERT(int, on_fail_action)                    AS on_fail_action,
                            retry_attempts,
                            retry_interval
                FROM        msdb.dbo.sysjobsteps
                WHERE       job_id = {jobId}
                ORDER BY    step_id", cancellationToken: cancellationToken);

            return t.Rows.Count == Steps.Count && Steps.Zip(t.Rows.Cast<DataRow>(), (step, row) =>
                (string)row["step_name"] == step.Name &&
                Equal((string)row["subsystem"], step.Subsystem) &&
                (string)row["command"] == step.Command &&
                (step.Database == null || Equal((string)row["database_name"], step.Database)) &&
                (int)row["on_success_action"] == (int)step.OnSuccess &&
                (int)row["on_fail_action"] == (int)step.OnFailure &&
                (int)row["retry_attempts"] == step.RetryAttempts &&
                (int)row["retry_interval"] == step.RetryInterval).All(i => i);
        }

        /// <summary>
        /// Returns <c>true</c> if the job has the schedules described and no other.
        /// </summary>
        async Task<bool> SchedulesMatchAsync(SqlConnection cnn, Guid jobId, CancellationToken cancellationToken)
        {
            var t = await cnn.LoadDataTableAsync($@"
                SELECT      s.name,
                            s.enabled,
                            s.freq_type,
                            s.freq_interval,
                            s.freq_subday_type,
                            s.freq_subday_interval,
                            s.freq_recurrence_factor,
                            s.active_start_time,
                            s.active_end_time
                FROM        msdb.dbo.sysjobschedules js
                INNER JOIN  msdb.dbo.sysschedules s
                    ON      s.schedule_id = js.schedule_id
                WHERE       js.job_id = {jobId}", cancellationToken: cancellationToken);

            var rows = t.Rows.Cast<DataRow>().ToList();
            return rows.Count == Schedules.Count && Schedules.All(s => rows.Any(row =>
                (string)row["name"] == s.Name &&
                (int)row["enabled"] == (s.Enabled ? 1 : 0) &&
                (int)row["freq_type"] == s.FrequencyType &&
                (int)row["freq_interval"] == s.FrequencyInterval &&
                (int)row["freq_subday_type"] == s.FrequencySubdayType &&
                (int)row["freq_subday_interval"] == s.FrequencySubdayInterval &&
                (int)row["freq_recurrence_factor"] == s.FrequencyRecurrenceFactor &&
                (int)row["active_start_time"] == s.ActiveStartTime &&
                (int)row["active_end_time"] == s.ActiveEndTime));
        }

        static bool Equal(string a, string b)
        {
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

    }

}
