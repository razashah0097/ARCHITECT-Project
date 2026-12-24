# Architect Design Department Portal

Customer requests, documents, fees, challans and messages (SRS version 1.0, section 8), customer accounts, and site inspections (from the quality SOP proposal). ASP.NET Core on .NET 10 LTS, MS SQL Server.

One application in three layers:

| Project | Layer | Holds |
|---|---|---|
| `src/ArchitectPortal.Web` | UI | Staff pages (`/staff`), customer pages (`/portal`), sign-in, live updates |
| `src/ArchitectPortal.Domain` | Domain | Entities and every business rule |
| `src/ArchitectPortal.Data` | DB | SQL Server tables, audit trail, plot lookup, file storage |

Web uses Domain and Data. Data uses Domain. Domain uses neither.

## Run it on your computer

Needs the .NET 10 SDK and a local SQL Server. Add the theme files first (see Theme below).

First set the connection string, `ConnectionStrings:Portal` in `src/ArchitectPortal.Web/appsettings.json`. The user name and password there are dummies, so the portal does not start until you replace them:

    Server=localhost;Database=ArchitectPortal;User Id=dummy_user;Password=dummy_password;TrustServerCertificate=True

- Use a SQL Server login that may create databases, because the first run creates `ArchitectPortal`.
- For a named instance such as SQL Express, write `Server=localhost\\SQLEXPRESS` in the JSON file.
- To keep your real password out of the repository, leave the file as it is and set the environment variable `ConnectionStrings__Portal` instead.

Then run:

    dotnet run --project src/ArchitectPortal.Web --launch-profile https

The first run creates the database with invented sample plots, a fee plan and these users, all with the password `Demo-Pass-2026`: `admin`, `architect`, `verifier`, `accounts`, `head`, `engineer`. This happens only in the Development environment.

To try it: sign in at `/staff` as `architect`, choose New request, find plot `101` block `A`, and generate the challan. As `accounts`, verify the payment. Then sign in at `/portal` with plot `101`, block `A`, CNIC `00000-0000001-1`. The sign-in code is shown on the page in Development.

To try a sign-up: open `/portal/sign-up`, use plot `102`, block `A`, CNIC `00000-0000002-2` and any PDF for the files, then approve it at `/staff/customers` as `verifier`. To try an inspection: share a drawing with the customer, open Site inspections in the portal and request a visit, arrange it as `head`, then record it as `engineer`.

## Connect the real plot records

The portal reads one view, `VW_ARCH_PLOT_INFO`, and never writes to `MEM_PLOT`.

1. Put your real column names into `db/plot-view.oracle.sql` and run it. For SQL Server, follow the view in `db/sample-plot-source.sqlserver.sql`.
2. Set `PlotSource:Provider` to `Oracle` or `SqlServer`, and `PlotSource:ConnectionString` to that database, for example `User Id=ARCH_PORTAL_RO;Password=...;Data Source=server:1521/service` for Oracle. Use a login that can only read the view. With `Oracle`, the site does not start when this connection is missing or is not written for Oracle.

The script here is a template. The version with the real table and column names is in the project's `ArchitectPortal.zip`, and stays out while this repository is public.

Each script in `db/` says on its first line whether it is for Oracle or SQL Server. The plot view is the only one for Oracle.

The view must show a block without the word "Block", so `BLOCK-A` becomes `A`. Customers can type `A`, `Block A` or `BLOCK-A`.

Plot sizes in the view and in the fee plans must be written the same way, for example `5 Marla`.

## Theme

The pages use the department's Vuexy theme (HTML, Bootstrap 5.1 edition, `vertical-menu-template`). The portal expects only the files it needs in `wwwroot/theme/vuexy/app-assets`, unchanged apart from an empty `en.json`. To use more of Vuexy, copy the file to the same place and link it in `Views/Shared/_Head.cshtml` or `_Scripts.cshtml`. The portal's own styles are in `css/portal.css`.

- Write icons as `<i data-feather="name"></i>`.
- This edition's spacing is not standard Bootstrap: `mb-50` is 0.5rem, `mb-1` is 1rem and `mb-2` is 1.5rem.
- **The Vuexy files are not in this repository.** Vuexy is licensed, so they must stay out while the repository is public. Before running the portal, copy `src/ArchitectPortal.Web/wwwroot/theme` from the project's `ArchitectPortal.zip` to the same place here. Git ignores that folder. Without it, the pages open but have no styling, menus or icons.

## Go live

1. Run `db/portal-schema.sql` on an empty database. Running it again is safe. SSMS works as it is; with `sqlcmd`, add the `-I` option.
2. Set these as environment variables or in a protected settings file: `ConnectionStrings__Portal`, `PlotSource__ConnectionString`, `Portal__BankName`, `Portal__BankAccountTitle`, `Portal__BankAccountNumber`, `FileStorage__RootPath` (a backed-up folder outside the site), `AllowedHosts`.
3. For the first start only, set `Seed__AdminPassword`. It creates the user `admin`, who must choose a new password. Remove the setting afterwards.
4. Publish with `dotnet publish src/ArchitectPortal.Web -c Release` and host it behind HTTPS. Sign-in cookies need HTTPS. For IIS, install the .NET 10 Hosting Bundle.
5. Behind a reverse proxy other than IIS, set `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true`, or every visitor shares one sign-in limit.

**SMS is not connected.** No gateway was named, so sign-in codes are not sent outside Development. Write a class that implements `ISmsSender` and register it in `Program.cs` in place of `NoGatewaySmsSender`. Until then, staff use "Give a sign-in code" on the request page, or customers use a user name and password. Messages about an approved or rejected sign-up are not sent either: the customer sees the answer when signing in.

**Before the first real inspection**, the structural engineer should review `/staff/inspection-stages`. The stages come from the SOP proposal. The checks are taken from its short stage descriptions, not from an approved checklist.

## Rules chosen where the SRS is silent

- Customers sign in with plot, block, CNIC **and** a one-time code. The first three can be known to other people. A user name and password also work, for customers who have them.
- An account opens in one of three ways: a verified payment, staff creating it with a temporary password, or a sign-up that staff approve. There is one account for each plot and CNIC.
- A sign-up gives no access until it is approved, and it cannot be approved unless plot, block and CNIC match the plot record. The form never tells the visitor whether they match.
- The registration number is kept but not checked, because the plot view has no such column yet.
- A customer whose account opens before payment can see the request, but uploads and messages open once payment is verified.
- Sign-in is checked against the plot records each time, so access ends if the plot is transferred.
- Account recovery is at the counter: staff check the CNIC, then change the number or give a code.
- One open request per plot. One open challan per request.
- A challan is due in 15 days (`Portal:ChallanDueDays`). A late deposit needs a new challan. A deposit made in time counts even if it is verified late.
- The deposit must equal the challan amount, and a bank reference can be used once.
- Fees are rounded to whole rupees. A fee plan can charge on plot area or covered area, and on a share of it.
- Out-of-house design (the customer's own architect) is recorded and asks for the architect's papers. The SRS does not describe that process further.
- Design type can be New, Revision or Extension, and urgency None, Urgent or Executive. These lists are a starting point.
- Drawing work starts only when payment is verified and every mandatory document is accepted.
- Payment is verified by Accounts. There is no bank integration yet.
- Uploads: PDF, JPG and PNG up to 20 MB; drawings also DWG and DXF, up to 100 MB. Files are not virus-scanned.

## Site inspection rules

- Visits open once a drawing is shared with the customer, and stay open after the request is completed.
- Stages go in order. The next one opens when the one before it is released, or when the engineer marks it as not needed and says why.
- The engineer assigned to the visit records findings and decides. The department head can stand in. The SOP proposal asks for an approved authority matrix, so confirm this.
- Every decision needs the drawing version used at the site, the inspection date and a site photo. A release also needs a result for every check, no deviation, and the latest drawing version. Hold and Re-inspection also need observations, who corrects it and by when.
- A decision is final. A new visit needs a note and a photo of the correction. Customers see findings only after the decision.
- Not included: response-time targets, automatic escalation, client signatures, and customer satisfaction. The proposal leaves targets until after a pilot.

## How the code is written

Keep new code simple enough to read without explanation:

- One class in each controller file, and one step on each line.
- Full names (`request`, `inspection`), not single letters. Short names only inside a one-line query.
- Constructors, `if` blocks and `null` checks written out in full. No clever shortcuts.
- Business rules go in the services of the Domain project. Controllers only call them and choose the page.

## Page layout

Long pages are one page with tabs: the request page, a site visit and the sign-up form. Pass a list of `TabItem` to `_Tabs` and give each section the id `pane-` plus the tab's id. A refresh or a saved form returns to the same tab, and `#t-documents` at the end of an address opens that tab.

## Tests

    dotnet test

They use a real SQL Server: LocalDB on Windows, or the server in `ARCHPORTAL_TEST_SQL`. Each run makes its own database and removes it. The Oracle test runs when `ARCHPORTAL_TEST_ORACLE` is set.

After changing an entity: `dotnet ef migrations add <Name> -p src/ArchitectPortal.Data -s src/ArchitectPortal.Data`, then regenerate the script with `dotnet ef migrations script --idempotent -p src/ArchitectPortal.Data -s src/ArchitectPortal.Data -o db/portal-schema.sql`.
