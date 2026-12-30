# Run the shared PMIS portfolio demo

The shared snapshot includes the 23 projects and 44 tasks shown on the administrator's Project Dashboard. The nine MSB projects include the different project status tabs, project-specific roles, an approved project deferral, and examples that link risks to issues and tasks on hold.

Use Windows with the .NET 10 SDK and SQL Server Express LocalDB. From the repository root, run the following in PowerShell. The command asks for a password that you choose for your local copy. Use at least eight characters with an uppercase letter, a digit, and a symbol.

```powershell
$env:ConnectionStrings__PMISConnection = 'Server=(localdb)\MSSQLLocalDB;Database=PMIS_PortfolioDemo;Trusted_Connection=True;TrustServerCertificate=True'
$demoPassword = Read-Host 'Choose a local demo password' -AsSecureString
$env:MsbDemo__Password = [System.Net.NetworkCredential]::new('', $demoPassword).Password
try {
    dotnet run --project PMIS --launch-profile https -- --initialize-msb-demo
    if ($LASTEXITCODE -ne 0) { throw 'Demo initialization failed.' }
} finally {
    Remove-Item Env:MsbDemo__Password
}
dotnet run --project PMIS --launch-profile https
```

Open [PMIS sign-in](https://localhost:7028/Account/Login) and use the password you chose with one of these accounts.

| Username | Where to start |
| --- | --- |
| `admin` | Sign in to land on the full **Project Dashboard** with portfolio health, team workload, executive alerts, issues, and risks. Open **Administration** to view account management. |
| `demo.msb.manager` | Open Projects and compare the status tabs. Open MSB First Aid Kit Readiness for the risk, issue, and on-hold task example. |
| `demo.msb.team` | Open My Projects to see assignments as Team Member, Team Lead, Project Manager, and Project Sponsor across different projects. |
| `demo.msb.sponsor` | Open Project Decisions or Sponsor Reports for the charter, deferral, and closeout walkthroughs. The snapshot decisions are dated December 2026. |
| `demo.msb.pmo` | Open the portfolio views for the Medical Services Branch. |

The importer uses a separate `PMIS_PortfolioDemo` database and refuses to import into a database that already has accounts or projects. If you installed the earlier nine-project demo, you can keep it and use the new connection string above. After the first import, start the app with the same connection string. Each copy is independent.

The demo dashboard uses 30 December 2026 as its report date so the starting project counts, milestone alerts, and overdue issue labels match the walkthrough. Other pages and regular PMIS databases use the current date.

If you already installed the portfolio demo when its administrator was named `demo.admin`, that username still works in your existing copy.

The snapshot uses demo display names and omits source credentials, contact details, personnel numbers, private updates, and uploaded documents. Additional portfolio projects use demo ownership and example descriptions. Use the demo accounts only with the local walkthrough database.
