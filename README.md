# JCF PMIS

PMIS uses ASP.NET Core MVC on .NET 10 and Microsoft SQL Server. Projects, project tasks, and weekly updates are stored in SQL Server. Use SQL Server Management Studio (SSMS) to administer the database. The dashboard and printable project status report use the projects visible to the signed-in account.

## Local setup

1. For local development the app defaults to the `PMIS_Development` database. In SSMS, connect to `(localdb)\MSSQLLocalDB` with Windows Authentication. To use another SQL Server instance or database, set `ConnectionStrings__PMISConnection`. Store credentials in your environment or a development secret store.
2. Set `BootstrapAdmin__Username`, `BootstrapAdmin__Email`, and `BootstrapAdmin__Password` in that environment. Use a unique temporary password meeting the on-screen password requirements.
3. Run `dotnet run --project PMIS --launch-profile https -- --initialize-database` once to create the schema, roles, and first administrator. Remove the bootstrap variables after setup.
4. Run `dotnet run --project PMIS --launch-profile https` and open the HTTPS address shown in the console. Sign in, change the temporary password, and use **Users** to create accounts.
5. Give managers and staff a formation. Use that same formation when planning projects and assigning tasks. Staff see projects they created or have tasks on. Managers see their formation's projects. Commanding Officers and Administrators see all projects. System Administrators open user management.

The initializer creates the database and tables when they are absent. If your existing PMIS database has an older schema, use a new database name or apply a reviewed schema migration before initialization.

To create the schema and roles before administrator credentials are available, run `dotnet run --project PMIS --launch-profile https -- --initialize-schema`. Run the administrator initialization in step 3 before signing in.

For an existing PMIS database, run `dotnet run --project PMIS --launch-profile https -- --initialize-resources` to add the inventory, request and stock history tables.

Run `dotnet run --project PMIS --launch-profile https -- --initialize-administration` on an existing database to enable account activity and sign-in statistics. PMIS counts sign-in outcomes from this point forward. Failed attempts are recorded without usernames or passwords.

Project users can request inventory for projects they can access. Managers review requests for their visible projects. Administrators and Commanding Officers can add resources and record stock receipts. Approval reserves stock, issuing moves it into use, and recording a return makes it available again.

To review the initial schema, set the connection string and run `dotnet run --project PMIS -- --print-database-schema`.

## Acceptance checks

- Confirm signed-out requests redirect to sign-in, three failed attempts lock a test account, a temporary password triggers the password-change screen, and the session expires after 20 minutes of inactivity.
- Create a manager and staff account in one formation plus a manager in another. Verify assignment and formation restrictions with both the navigation and direct project URLs.
- As a manager, create a project, assign a task, and record a weekly update with highlights, risks, next steps, and issues. Check that the dashboard, project details, and task list reflect saved records.
- Open the same record in two sessions. Save from the first session, then submit the older form and verify that PMIS reports a conflict.
- Verify that staff cannot delete project records and that managers cannot delete records outside their formation.

VPN access, TLS termination, static addressing, backups, and production load and recovery checks depend on the deployment environment.
