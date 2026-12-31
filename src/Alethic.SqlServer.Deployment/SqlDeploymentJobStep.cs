using System;
using System.Globalization;

namespace Alethic.SqlServer.Deployment
{

    /// <summary>
    /// Describes a step of a SQL Server Agent job.
    /// </summary>
    public class SqlDeploymentJobStep
    {

        /// <summary>
        /// Gets or sets the name of the step.
        /// </summary>
        public SqlDeploymentExpression? Name { get; set; }

        /// <summary>
        /// Gets or sets the subsystem that runs the command, as SQL Server Agent names it: 'TSQL', the
        /// default, 'CmdExec', 'PowerShell', 'SSIS' and so on.
        /// </summary>
        public SqlDeploymentExpression? Subsystem { get; set; }

        /// <summary>
        /// Gets or sets the database a T-SQL step runs in. The default is 'master'.
        /// </summary>
        public SqlDeploymentExpression? Database { get; set; }

        /// <summary>
        /// Gets or sets the command the step runs.
        /// </summary>
        public SqlDeploymentExpression? Command { get; set; }

        /// <summary>
        /// Gets or sets what follows when the step succeeds: 'Next', 'Success' or 'Failure'. The default
        /// is the next step, and for the last one to end the job with success.
        /// </summary>
        public SqlDeploymentExpression? OnSuccess { get; set; }

        /// <summary>
        /// Gets or sets what follows when the step fails: 'Next', 'Success' or 'Failure'. The default is
        /// to end the job with failure.
        /// </summary>
        public SqlDeploymentExpression? OnFailure { get; set; }

        /// <summary>
        /// Gets or sets how many times a failed step is tried again. The default is 0.
        /// </summary>
        public SqlDeploymentExpression? RetryAttempts { get; set; }

        /// <summary>
        /// Gets or sets the minutes between attempts. The default is 0.
        /// </summary>
        public SqlDeploymentExpression? RetryInterval { get; set; }

        /// <summary>
        /// Resolves the configuration of the step.
        /// </summary>
        /// <param name="context"></param>
        /// <param name="job"></param>
        /// <param name="last"></param>
        /// <returns></returns>
        internal SqlDeploymentJobStepConfig Compile(SqlDeploymentCompileContext context, string job, bool last)
        {
            var name = Name?.Expand(context);
            if (string.IsNullOrEmpty(name))
                throw new SqlDeploymentException($"A step of job '{job}' has no Name.");

            var command = Command?.Expand(context)?.Trim();
            if (string.IsNullOrEmpty(command))
                throw new SqlDeploymentException($"Step '{name}' of job '{job}' has no command.");

            var subsystem = SqlDeploymentJob.NullIfEmpty(Subsystem?.Expand(context)) ?? "TSQL";
            var database = SqlDeploymentJob.NullIfEmpty(Database?.Expand(context));
            var isTsql = string.Equals(subsystem, "TSQL", StringComparison.OrdinalIgnoreCase);
            if (isTsql == false && database != null)
                throw new SqlDeploymentException($"Step '{name}' of job '{job}' has a Database, which only a TSQL step runs in.");

            return new SqlDeploymentJobStepConfig(
                name,
                subsystem,
                isTsql ? database ?? "master" : null,
                command,
                ParseOutcome(OnSuccess, last ? SqlDeploymentJobStepOutcome.Success : SqlDeploymentJobStepOutcome.Next),
                ParseOutcome(OnFailure, SqlDeploymentJobStepOutcome.Failure),
                ParseCount(RetryAttempts, nameof(RetryAttempts)),
                ParseCount(RetryInterval, nameof(RetryInterval)));

            SqlDeploymentJobStepOutcome ParseOutcome(SqlDeploymentExpression? expression, SqlDeploymentJobStepOutcome defaultValue)
            {
                var value = expression?.Expand(context);
                var outcome = value?.ToLowerInvariant() switch
                {
                    null or "" => defaultValue,
                    "next" => SqlDeploymentJobStepOutcome.Next,
                    "success" => SqlDeploymentJobStepOutcome.Success,
                    "failure" => SqlDeploymentJobStepOutcome.Failure,
                    _ => throw new SqlDeploymentException($"Step '{name}' of job '{job}' has outcome '{value}'; it must be 'Next', 'Success' or 'Failure'."),
                };

                if (last && outcome == SqlDeploymentJobStepOutcome.Next)
                    throw new SqlDeploymentException($"Step '{name}' is the last of job '{job}', so no step is next.");

                return outcome;
            }

            int ParseCount(SqlDeploymentExpression? expression, string attribute)
            {
                var value = expression?.Expand(context);
                if (string.IsNullOrEmpty(value))
                    return 0;

                return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var i) ? i : throw new SqlDeploymentException($"Step '{name}' of job '{job}' has {attribute} '{value}'; it must be a whole number.");
            }
        }

    }

}
