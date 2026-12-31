namespace Alethic.SqlServer.Deployment
{

    /// <summary>
    /// What follows a job step. The values are SQL Server Agent's own.
    /// </summary>
    public enum SqlDeploymentJobStepOutcome
    {

        /// <summary>
        /// The job ends, reporting success.
        /// </summary>
        Success = 1,

        /// <summary>
        /// The job ends, reporting failure.
        /// </summary>
        Failure = 2,

        /// <summary>
        /// The job goes on to its next step.
        /// </summary>
        Next = 3,

    }

}
