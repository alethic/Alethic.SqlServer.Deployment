using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Xml.Linq;

using FluentAssertions;

using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Alethic.SqlServer.Deployment.Tests
{

    /// <summary>
    /// The Jobs and DropJob steps: what a manifest compiles to, and what it does to a LocalDB instance,
    /// which keeps SQL Server Agent's jobs though it has no Agent to run them. The LocalDB tests are
    /// inconclusive when LocalDB is not available on the machine.
    /// </summary>
    [TestClass]
    public class SqlDeploymentJobTests
    {

        const string InstanceConnectionString = @"Data Source=(localdb)\MSSQLLocalDB;Integrated Security=True;TrustServerCertificate=True";

        const string Step = @"<Step Name=""Run"">SELECT 1</Step>";

        static SqlDeploymentPlan Compile(string content, params (string Name, string Value)[] arguments)
        {
            var parameters = string.Concat(arguments.Select(i => $@"<Parameter Name=""{i.Name}"" />"));
            return SqlDeployment.Load(XDocument.Parse($@"
<Deployment xmlns=""https://cogito.cx/schemas/SqlServer.Deployment/manifest/2020"">
    {parameters}
    <Target Name=""Jobs"">
        <Instance Name=""(localdb)\MSSQLLocalDB"">{content}</Instance>
    </Target>
</Deployment>")).Compile(arguments.ToDictionary(i => i.Name, i => i.Value));
        }

        static SqlDeploymentJobAction CompileJob(string content)
        {
            return (SqlDeploymentJobAction)Compile($@"<Jobs Category=""Test""><Job Name=""A"">{content}</Job></Jobs>").Targets["Jobs"].Actions[0];
        }

        static SqlDeploymentJobScheduleConfig CompileSchedule(string attributes)
        {
            return CompileJob($@"{Step}<Schedule Name=""S"" {attributes} />").Schedules[0];
        }

        [TestMethod]
        public void Jobs_with_empty_category_should_compile_no_steps()
        {
            Compile($@"<Jobs Category=""[Category]""><Job Name=""A"">{Step}</Job></Jobs>", ("Category", "")).Targets["Jobs"].Actions.Should().BeEmpty();
        }

        [TestMethod]
        public void Jobs_without_category_should_fail_compile()
        {
            Action compile = () => Compile($@"<Jobs><Job Name=""A"">{Step}</Job></Jobs>");
            compile.Should().Throw<SqlDeploymentException>();
        }

        [TestMethod]
        public void Jobs_should_compile_each_job_then_the_category()
        {
            var a = Compile($@"<Jobs Category=""Test"" DropJobsNotInSource=""true""><Job Name=""A"">{Step}</Job><Job Name=""B"">{Step}</Job></Jobs><DropJob Name=""C"" />").Targets["Jobs"].Actions;
            a.Should().HaveCount(4);
            ((SqlDeploymentJobAction)a[0]).Name.Should().Be("A");
            ((SqlDeploymentJobAction)a[1]).Name.Should().Be("B");
            ((SqlDeploymentJobCategoryAction)a[2]).Jobs.Should().Equal("A", "B");
            ((SqlDeploymentDropJobAction)a[3]).Name.Should().Be("C");
        }

        [TestMethod]
        public void Category_without_jobs_should_compile_to_an_empty_category()
        {
            var a = Compile(@"<Jobs Category=""Test"" DropJobsNotInSource=""true"" />").Targets["Jobs"].Actions;
            ((SqlDeploymentJobCategoryAction)a.Single()).Jobs.Should().BeEmpty();
        }

        [TestMethod]
        public void Steps_should_go_on_to_the_next_and_the_last_should_end_the_job()
        {
            var a = CompileJob(@"
                <Step Name=""One"" Database=""D"">
                    EXEC dbo.One;
                </Step>
                <Step Name=""Two"" Subsystem=""CmdExec"" OnFailure=""Success"" RetryAttempts=""2"" RetryInterval=""5"">two.exe</Step>");

            a.Steps[0].Subsystem.Should().Be("TSQL");
            a.Steps[0].Database.Should().Be("D");
            a.Steps[0].Command.Should().Be("EXEC dbo.One;");
            a.Steps[0].OnSuccess.Should().Be(SqlDeploymentJobStepOutcome.Next);
            a.Steps[0].OnFailure.Should().Be(SqlDeploymentJobStepOutcome.Failure);
            a.Steps[1].Database.Should().BeNull();
            a.Steps[1].OnSuccess.Should().Be(SqlDeploymentJobStepOutcome.Success);
            a.Steps[1].OnFailure.Should().Be(SqlDeploymentJobStepOutcome.Success);
            a.Steps[1].RetryAttempts.Should().Be(2);
            a.Steps[1].RetryInterval.Should().Be(5);
        }

        [TestMethod]
        [DataRow(@"")]
        [DataRow(@"<Step Name=""A""></Step>")]
        [DataRow(@"<Step>SELECT 1</Step>")]
        [DataRow(@"<Step Name=""A"" OnFailure=""Next"">SELECT 1</Step>")]
        [DataRow(@"<Step Name=""A"" OnFailure=""Stop"">SELECT 1</Step>")]
        [DataRow(@"<Step Name=""A"" RetryAttempts=""-1"">SELECT 1</Step>")]
        [DataRow(@"<Step Name=""A"" Subsystem=""CmdExec"" Database=""D"">a.exe</Step>")]
        public void Invalid_steps_should_fail_compile(string steps)
        {
            Action compile = () => CompileJob(steps);
            compile.Should().Throw<SqlDeploymentException>();
        }

        [TestMethod]
        [DataRow(@"", 4, 1, 0, 1, 0, 0, 235959)]
        [DataRow(@"Time=""05:00""", 4, 1, 0, 1, 0, 50000, 235959)]
        [DataRow(@"Days=""Sunday"" Time=""01:30""", 8, 1, 1, 1, 0, 13000, 235959)]
        [DataRow(@"Days=""Monday, Tuesday Wednesday Thursday Friday Saturday""", 8, 126, 1, 1, 0, 0, 235959)]
        [DataRow(@"DayOfMonth=""15"" Time=""23:59:30""", 16, 15, 1, 1, 0, 235930, 235959)]
        [DataRow(@"Every=""00:15""", 4, 1, 0, 4, 15, 0, 235959)]
        [DataRow(@"Every=""02:00"" Time=""06:00"" Until=""18:00""", 4, 1, 0, 8, 2, 60000, 180000)]
        [DataRow(@"Every=""00:00:30""", 4, 1, 0, 2, 30, 0, 235959)]
        public void Schedule_should_compile_to_agent_values(string attributes, int type, int interval, int recurrence, int subdayType, int subdayInterval, int start, int end)
        {
            var s = CompileSchedule(attributes);
            s.FrequencyType.Should().Be(type);
            s.FrequencyInterval.Should().Be(interval);
            s.FrequencyRecurrenceFactor.Should().Be(recurrence);
            s.FrequencySubdayType.Should().Be(subdayType);
            s.FrequencySubdayInterval.Should().Be(subdayInterval);
            s.ActiveStartTime.Should().Be(start);
            s.ActiveEndTime.Should().Be(end);
        }

        [TestMethod]
        [DataRow(@"Days=""Someday""")]
        [DataRow(@"Days=""1""")]
        [DataRow(@"DayOfMonth=""32""")]
        [DataRow(@"Days=""Sunday"" DayOfMonth=""1""")]
        [DataRow(@"Time=""25:00""")]
        [DataRow(@"Time=""5""")]
        [DataRow(@"Every=""00:00""")]
        [DataRow(@"Every=""00:00:05""")]
        [DataRow(@"Every=""02:01""")]
        [DataRow(@"Until=""18:00""")]
        [DataRow(@"Enabled=""maybe""")]
        public void Invalid_schedule_should_fail_compile(string attributes)
        {
            Action compile = () => CompileSchedule(attributes);
            compile.Should().Throw<SqlDeploymentException>();
        }

        [TestMethod]
        public void Job_described_twice_should_fail_compile()
        {
            Action compile = () => Compile($@"<Jobs Category=""Test""><Job Name=""A"">{Step}</Job><Job Name=""a"">{Step}</Job></Jobs>");
            compile.Should().Throw<SqlDeploymentException>();
        }

        [TestMethod]
        public async Task Job_should_be_created_left_alone_changed_and_dropped()
        {
            await using var server = await LocalServer.OpenAsync();
            var job = server.Name("Job");

            string Manifest(string command, string time) => $@"
                <Jobs Category=""{server.Category}"">
                    <Job Name=""{job}"" Description=""It's a test"">
                        <Step Name=""One"" Database=""msdb"">{command}</Step>
                        <Step Name=""Two"" Subsystem=""CmdExec"" OnFailure=""Success"">echo two</Step>
                        <Schedule Name=""Nightly"" Days=""Monday Friday"" Time=""{time}"" />
                        <Schedule Name=""Often"" Every=""00:15"" />
                    </Job>
                </Jobs>";

            // missing: created
            (await server.ExecuteAsync(Manifest("SELECT N'é', 1", "05:00"))).Should().Contain($"Created job {job}.");
            var id = await server.ScalarAsync($"SELECT job_id FROM msdb.dbo.sysjobs WHERE name = N'{job}'");
            id.Should().BeOfType<Guid>();
            (await server.ScalarAsync($"SELECT description FROM msdb.dbo.sysjobs WHERE job_id = '{id}'")).Should().Be("It's a test");
            (await server.ScalarAsync($"SELECT command FROM msdb.dbo.sysjobsteps WHERE job_id = '{id}' AND step_id = 1")).Should().Be("SELECT N'é', 1");
            (await server.ScalarAsync($"SELECT COUNT(*) FROM msdb.dbo.sysjobschedules WHERE job_id = '{id}'")).Should().Be(2);
            (await server.ScalarAsync($"SELECT COUNT(*) FROM msdb.dbo.sysjobservers WHERE job_id = '{id}' AND server_id = 0")).Should().Be(1);

            // the same again: not touched
            var version = await server.ScalarAsync($"SELECT version_number FROM msdb.dbo.sysjobs WHERE job_id = '{id}'");
            (await server.ExecuteAsync(Manifest("SELECT N'é', 1", "05:00"))).Should().Contain($"Job {job} matches.");
            (await server.ScalarAsync($"SELECT version_number FROM msdb.dbo.sysjobs WHERE job_id = '{id}'")).Should().Be(version);

            // a different command and time: changed in place
            (await server.ExecuteAsync(Manifest("SELECT 2", "06:00"))).Should().Contain($"Changed job {job}: steps, schedules.");
            (await server.ScalarAsync($"SELECT job_id FROM msdb.dbo.sysjobs WHERE name = N'{job}'")).Should().Be(id);
            (await server.ScalarAsync($"SELECT command FROM msdb.dbo.sysjobsteps WHERE job_id = '{id}' AND step_id = 1")).Should().Be("SELECT 2");
            (await server.ScalarAsync($"SELECT start_step_id FROM msdb.dbo.sysjobs WHERE job_id = '{id}'")).Should().Be(1);
            (await server.ScalarAsync($"SELECT COUNT(*) FROM msdb.dbo.sysjobschedules js JOIN msdb.dbo.sysschedules s ON s.schedule_id = js.schedule_id WHERE js.job_id = '{id}' AND s.active_start_time = 60000")).Should().Be(1);

            // edited by hand: put back
            await server.NonQueryAsync($"EXEC msdb.dbo.sp_update_job @job_id = '{id}', @enabled = 0");
            (await server.ExecuteAsync(Manifest("SELECT 2", "06:00"))).Should().Contain($"Changed job {job}: enabled.");
            (await server.ScalarAsync($"SELECT CONVERT(int, enabled) FROM msdb.dbo.sysjobs WHERE job_id = '{id}'")).Should().Be(1);

            // no longer described: dropped, with its schedules
            (await server.ExecuteAsync($@"<Jobs Category=""{server.Category}"" DropJobsNotInSource=""true"" />")).Should().Contain($"Dropped job {job}.");
            (await server.JobExistsAsync(job)).Should().BeFalse();
        }

        [TestMethod]
        [DataRow(@"")]
        [DataRow(@"DropJobsNotInSource=""""")]
        [DataRow(@"DropJobsNotInSource=""false""")]
        public async Task Job_no_longer_described_should_be_left_alone_unless_asked(string attribute)
        {
            await using var server = await LocalServer.OpenAsync();
            var (kept, gone) = (server.Name("Kept"), server.Name("Gone"));
            await server.ExecuteAsync($@"<Jobs Category=""{server.Category}""><Job Name=""{kept}"">{Step}</Job><Job Name=""{gone}"">{Step}</Job></Jobs>");

            await server.ExecuteAsync($@"<Jobs Category=""{server.Category}"" {attribute}><Job Name=""{kept}"">{Step}</Job></Jobs>");
            (await server.JobExistsAsync(gone)).Should().BeTrue();
        }

        [TestMethod]
        public async Task Jobs_of_another_category_should_be_left_alone()
        {
            await using var server = await LocalServer.OpenAsync();
            var other = server.Name("Other");
            await server.NonQueryAsync($"EXEC msdb.dbo.sp_add_job @job_name = N'{other}'");

            await server.ExecuteAsync($@"<Jobs Category=""{server.Category}"" DropJobsNotInSource=""true""><Job Name=""{server.Name("Job")}"">{Step}</Job></Jobs>");
            (await server.JobExistsAsync(other)).Should().BeTrue();
        }

        [TestMethod]
        public async Task Job_of_another_category_should_be_brought_into_this_one()
        {
            await using var server = await LocalServer.OpenAsync();
            var job = server.Name("Job");
            await server.NonQueryAsync($"EXEC msdb.dbo.sp_add_job @job_name = N'{job}'");

            (await server.ExecuteAsync($@"<Jobs Category=""{server.Category}""><Job Name=""{job}"">{Step}</Job></Jobs>")).Should().Contain($"Changed job {job}: category, steps, target server.");
            (await server.ScalarAsync($"SELECT c.name FROM msdb.dbo.sysjobs j JOIN msdb.dbo.syscategories c ON c.category_id = j.category_id WHERE j.name = N'{job}'")).Should().Be(server.Category);
        }

        [TestMethod]
        public async Task Built_in_category_should_fail_and_its_jobs_be_left_alone()
        {
            await using var server = await LocalServer.OpenAsync();
            var other = server.Name("Other");
            await server.NonQueryAsync($"EXEC msdb.dbo.sp_add_job @job_name = N'{other}'");

            Func<Task> execute = () => server.ExecuteAsync(@"<Jobs Category=""[Uncategorized (Local)]"" DropJobsNotInSource=""true"" />");
            await execute.Should().ThrowAsync<SqlDeploymentException>();
            (await server.JobExistsAsync(other)).Should().BeTrue();
        }

        [TestMethod]
        public async Task Dry_run_should_report_and_change_nothing()
        {
            await using var server = await LocalServer.OpenAsync();
            var (kept, gone, added) = (server.Name("Kept"), server.Name("Gone"), server.Name("Added"));
            await server.ExecuteAsync($@"<Jobs Category=""{server.Category}""><Job Name=""{kept}"">{Step}</Job><Job Name=""{gone}"">{Step}</Job></Jobs>");

            var log = await server.ExecuteAsync($@"<Jobs Category=""{server.Category}"" DropJobsNotInSource=""true""><Job Name=""{kept}"" Enabled=""false"">{Step}</Job><Job Name=""{added}"">{Step}</Job></Jobs>", dryRun: true);
            log.Should().Contain($"Dry run: would change job {kept}: enabled.");
            log.Should().Contain($"Dry run: would create job {added}.");
            log.Should().Contain($"Dry run: would drop job {gone}.");

            (await server.ScalarAsync($"SELECT CONVERT(int, enabled) FROM msdb.dbo.sysjobs WHERE name = N'{kept}'")).Should().Be(1);
            (await server.JobExistsAsync(gone)).Should().BeTrue();
            (await server.JobExistsAsync(added)).Should().BeFalse();
        }

        [TestMethod]
        public async Task Failed_change_should_leave_the_job_as_it_was()
        {
            await using var server = await LocalServer.OpenAsync();
            var job = server.Name("Job");
            await server.ExecuteAsync($@"<Jobs Category=""{server.Category}""><Job Name=""{job}"">{Step}</Job></Jobs>");

            Func<Task> execute = () => server.ExecuteAsync($@"<Jobs Category=""{server.Category}""><Job Name=""{job}""><Step Name=""Run"" Subsystem=""NoSuchSubsystem"">x</Step></Job></Jobs>");
            await execute.Should().ThrowAsync<Exception>();
            (await server.ScalarAsync($"SELECT s.command FROM msdb.dbo.sysjobs j JOIN msdb.dbo.sysjobsteps s ON s.job_id = j.job_id WHERE j.name = N'{job}'")).Should().Be("SELECT 1");
        }

        [TestMethod]
        public async Task Schedule_shared_with_another_job_should_stay_with_it()
        {
            await using var server = await LocalServer.OpenAsync();
            var (job, other) = (server.Name("Job"), server.Name("Other"));
            await server.ExecuteAsync($@"<Jobs Category=""{server.Category}""><Job Name=""{job}"">{Step}<Schedule Name=""{job}"" Time=""05:00"" /></Job></Jobs>");
            await server.NonQueryAsync($"EXEC msdb.dbo.sp_add_job @job_name = N'{other}'; EXEC msdb.dbo.sp_attach_schedule @job_name = N'{other}', @schedule_name = N'{job}'");

            await server.ExecuteAsync($@"<Jobs Category=""{server.Category}""><Job Name=""{job}"">{Step}<Schedule Name=""{job}"" Time=""06:00"" /></Job></Jobs>");
            (await server.ScalarAsync($"SELECT s.active_start_time FROM msdb.dbo.sysjobs j JOIN msdb.dbo.sysjobschedules js ON js.job_id = j.job_id JOIN msdb.dbo.sysschedules s ON s.schedule_id = js.schedule_id WHERE j.name = N'{other}'")).Should().Be(50000);
        }

        [TestMethod]
        public async Task DropJob_should_drop_a_job_and_accept_one_that_is_gone()
        {
            await using var server = await LocalServer.OpenAsync();
            var job = server.Name("Job");
            await server.NonQueryAsync($"EXEC msdb.dbo.sp_add_job @job_name = N'{job}'");

            (await server.ExecuteAsync($@"<DropJob Name=""{job}"" />")).Should().Contain($"Dropped job {job}.");
            (await server.JobExistsAsync(job)).Should().BeFalse();
            (await server.ExecuteAsync($@"<DropJob Name=""{job}"" />")).Should().Contain($"Job {job} does not exist.");
        }

        [TestMethod]
        public async Task DropJob_should_drop_the_job_of_a_maintenance_plan()
        {
            await using var server = await LocalServer.OpenAsync();
            var job = server.Name("Plan.Subplan_1");
            await server.NonQueryAsync($@"
                DECLARE @job_id uniqueidentifier, @plan_id uniqueidentifier = NEWID();
                EXEC msdb.dbo.sp_add_job @job_name = N'{job}', @job_id = @job_id OUTPUT;
                INSERT INTO msdb.dbo.sysmaintplan_subplans (subplan_id, subplan_name, plan_id, job_id) VALUES (NEWID(), N'Subplan_1', @plan_id, @job_id);");

            await server.ExecuteAsync($@"<DropJob Name=""{job}"" />");
            (await server.JobExistsAsync(job)).Should().BeFalse();
        }

        /// <summary>
        /// The LocalDB instance, with names and a category of one test's own, which it cleans up.
        /// </summary>
        sealed class LocalServer : IAsyncDisposable
        {

            readonly string id = Guid.NewGuid().ToString("N");

            public static async Task<LocalServer> OpenAsync()
            {
                try
                {
                    using var connection = new SqlConnection(InstanceConnectionString);
                    await connection.OpenAsync();
                }
                catch (SqlException)
                {
                    Assert.Inconclusive("LocalDB is not available.");
                }

                return new LocalServer();
            }

            public string Category => "AlethicJobs_" + id;

            public string Name(string name) => $"AlethicJob_{id}_{name}";

            public async Task<IReadOnlyList<string>> ExecuteAsync(string content, bool dryRun = false)
            {
                var logger = new ListLogger();
                await new SqlDeploymentExecutor(Compile(content), logger, dryRun).ExecuteAsync("Jobs");
                return logger.Messages;
            }

            public async Task<bool> JobExistsAsync(string name) => await ScalarAsync($"SELECT COUNT(*) FROM msdb.dbo.sysjobs WHERE name = N'{name}'") is int and 1;

            public async Task<object> ScalarAsync(string sql)
            {
                using var connection = new SqlConnection(InstanceConnectionString);
                await connection.OpenAsync();
                using var command = connection.CreateCommand();
                command.CommandText = sql;
                return await command.ExecuteScalarAsync();
            }

            public Task NonQueryAsync(string sql) => ScalarAsync(sql);

            public async ValueTask DisposeAsync()
            {
                await NonQueryAsync($@"
                    DECLARE @sql nvarchar(max) = N'';
                    DELETE FROM msdb.dbo.sysmaintplan_subplans WHERE job_id IN (SELECT job_id FROM msdb.dbo.sysjobs WHERE name LIKE N'AlethicJob[_]{id}[_]%');
                    SELECT @sql += N'EXEC msdb.dbo.sp_delete_job @job_id = ''' + CONVERT(nvarchar(36), job_id) + N''';' FROM msdb.dbo.sysjobs WHERE name LIKE N'AlethicJob[_]{id}[_]%';
                    EXEC sys.sp_executesql @sql;
                    IF EXISTS (SELECT * FROM msdb.dbo.syscategories WHERE name = N'{Category}')
                        EXEC msdb.dbo.sp_delete_category @class = 'JOB', @name = N'{Category}';");
            }

        }

        sealed class ListLogger : ILogger
        {

            readonly List<string> messages = new List<string>();

            public IReadOnlyList<string> Messages => messages;

            public IDisposable BeginScope<TState>(TState state) => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception exception, Func<TState, Exception, string> formatter)
            {
                lock (messages)
                    messages.Add(formatter(state, exception));
            }

        }

    }

}
