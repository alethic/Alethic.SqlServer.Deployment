using System;

namespace Alethic.SqlServer.Deployment
{

    /// <summary>
    /// Describes the desired configuration of a job step.
    /// </summary>
    public class SqlDeploymentJobStepConfig
    {

        /// <summary>
        /// Initializes a new instance.
        /// </summary>
        public SqlDeploymentJobStepConfig(string name, string subsystem, string database, string command, SqlDeploymentJobStepOutcome onSuccess, SqlDeploymentJobStepOutcome onFailure, int retryAttempts, int retryInterval)
        {
            Name = name ?? throw new ArgumentNullException(nameof(name));
            Subsystem = subsystem ?? throw new ArgumentNullException(nameof(subsystem));
            Database = database;
            Command = command ?? throw new ArgumentNullException(nameof(command));
            OnSuccess = onSuccess;
            OnFailure = onFailure;
            RetryAttempts = retryAttempts;
            RetryInterval = retryInterval;
        }

        /// <summary>
        /// Gets the name of the step.
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// Gets the subsystem that runs the command.
        /// </summary>
        public string Subsystem { get; }

        /// <summary>
        /// Gets the database a T-SQL step runs in; null for another subsystem.
        /// </summary>
        public string Database { get; }

        /// <summary>
        /// Gets the command the step runs.
        /// </summary>
        public string Command { get; }

        /// <summary>
        /// Gets what follows when the step succeeds.
        /// </summary>
        public SqlDeploymentJobStepOutcome OnSuccess { get; }

        /// <summary>
        /// Gets what follows when the step fails.
        /// </summary>
        public SqlDeploymentJobStepOutcome OnFailure { get; }

        /// <summary>
        /// Gets how many times a failed step is tried again.
        /// </summary>
        public int RetryAttempts { get; }

        /// <summary>
        /// Gets the minutes between attempts.
        /// </summary>
        public int RetryInterval { get; }

    }

}
