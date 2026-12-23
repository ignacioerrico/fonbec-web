# FONBEC Web

[![MIT License](https://img.shields.io/badge/license-MIT-green.svg)](https://github.com/ignacioerrico/fonbec-web/blob/main/LICENSE.txt)

[![CI/CD Pipeline](https://github.com/ignacioerrico/fonbec-web/actions/workflows/ci-cd.yml/badge.svg)](https://github.com/ignacioerrico/fonbec-web/actions/workflows/ci-cd.yml)

![Problem overview](doc/img/problem-overview.jpg)

## Problem statement

![Argentina flag](https://github.com/madebybowtie/FlagKit/raw/master/Assets/PNG/AR@2x.png?raw=true)

### Castellano

[FONBEC](http://www.fonbec.org.ar/) es una fundación de Argentina que conecta
dos mundos: el de chicos que quieren estudiar (_becarios_) y el de personas que
los quieren ayudar (_padrinos_ y _madrinas_).

Uno de los [pilares de FONBEC](https://www.fonbec.org.ar/?page_id=12) es la
**carta**, que incentiva la relación entre padrino y ahijado.  De esta manera,
el ahijado no es un ser anónimo.

Hay fechas preestableciadas para el envío de una carta por parte de los
becarios, y un grupo de _voluntarios_ se encarga de leerlas (para detectar
necesidades o problemas que puedan existir) y de enviárselas al padrino o
madrina correspondiente.  Ese proceso se estuvo haciendo de manera manual, lo
que no solo demanda tiempo, sino que también es proclive a errores humanos
(cartas que no se envían, cartas que se envían a la persona incorrecta, etc.).

Uno de los objetivos de este proyecto es automatizar ese proceso para que cada
persona que interviene pueda enfocarse en su rol.

![USA flag](https://github.com/madebybowtie/FlagKit/raw/master/Assets/PNG/US@2x.png?raw=true)

### English

[FONBEC](http://www.fonbec.org.ar/) is a nonprofit organization based in
Argentina that connects students who want to continue their education but lack
the necessary resources (_grantees_) with individuals who want to support them
(_benefactors_).

One of the organization's core pillars is the **letter**, which fosters a
personal relationship between grantees and benefactors, ensuring that grantees
are not treated as "anonymous entities."

Throughout the year, there are designated dates for grantees to send letters to
their benefactors. A team of _volunteers_ reviews these letters to identify any
needs or concerns the students may have. We then forward the letters to the
appropriate benefactor. This process has been done manually, which not only
makes it time-consuming but also prone to errors (such as undelivered letters or
letters sent to the wrong recipient).

A key objective of this project is to automate this process, enabling everyone
involved to focus more effectively on their specific roles.

----

## Setting up your development environment

The solution is implemented with ASP.NET Core Blazor 10, so the [.NET 10.0
SDK](https://dotnet.microsoft.com/en-us/download) is required. If you're using
[Visual Studio 2026](https://visualstudio.microsoft.com/) you should be all set.

### Database

It uses Entity Framework Core with a code-first approach and is configured to
use **SQL Server**. If you use Visual Studio, just make sure the _Data storage
and processing_ workload is enabled. (Visual Studio Installer → Modify →
Workloads → Data storage and processing). Otherwise, install [SQL Server
2025](https://www.microsoft.com/en-us/sql-server/sql-server-downloads).

In `appsettings.json`, set `Server` in the `FonbecWebDbContextConnection`
connection string to a SQL Server instance that exists on your machine. To list
the SQL Server instances on your machine, execute this command:

`sqllocaldb i`

You may also use a different database name.

**Don't commit any changes you make to the connection string.**

Start the application to update the database. Startup applies schema migrations,
backfills missing chapter sender addresses from configuration, and then enforces
the required sender column. For existing development databases, do not apply the
`RequireChapterSenderEmailAddress` migration directly before the startup backfill.

The following data is seeded in the corresponding tables following the [official
recommendations](https://learn.microsoft.com/en-us/ef/core/modeling/data-seeding):
- Roles
- Default user (admin)

The different roles are hard-coded, since they respond to a business
requirement.

The default user, which has a role of Admin, is created based on a configurable
username and password. For security reasons, those should be set as a secrets
and never exposed in version control. Add them as user secrets (right-click on
the UI project, `Fonbec.Web.Ui` &rarr; Manage User Secrets) with this format:

```json
"AdminUser": {
  "FirstName": "",
  "LastName": "",
  "NickName": "",
  "Gender": "Unknown|Male|Female",
  "Username": "",
  "Password": ""
}
```

Assign a value to each field.
- `NickName` is optional.
- Not setting `Gender` will set the value `Unknown`.

Do not change the admin user in config after the app has created it.  Startup
only creates the user when `Username` is not already taken.  There is no
separate email setting: `Username` is stored as both the username and the
email.  A later edit is not applied to that account.

- Same `Username`, new `Password`: the existing admin is left as-is.  The app
still starts.  Sign-in with the new password fails; the original password still
works.
- New `Username`: startup creates a second admin with that username, the same
value as email, the new password, and the Admin role.  The original admin
remains and can still sign in with the old password.  Startup fails only when
that second user cannot be created, because the password does not meet the
Identity rules or the username or email is already taken.
- A case-only change to `Username` is treated as the same user, so the password
is left unchanged.

### Sending emails

ASP.NET Core Identity relies on classes that send emails.  For that purpose,
this needs to be set in the user secrets too:

```json
"Email": {
  "ProvisionedDomains": [],
  "DefaultSenderAddress": "",
  "IdentitySenderAddress": "",
  "ReplyToEmail": "",
  "ReplyToDisplayName": ""
}
```

Configure at least one valid, provider-provisioned DNS domain. Duplicate domains
are ignored, and domain comparisons are case-insensitive. Chapter creation and
editing require a local part and a selection from these domains. Each chapter's
complete sender address is stored in the database; notifications resolve it from
a thread-safe singleton cache, initialized before notification processing starts.
Chapter saves/deletions synchronize the cache only after successful persistence.

`DefaultSenderAddress` is only for backfilling existing development chapters with
no sender. It never replaces an existing address or serves as an email fallback.

`IdentitySenderAddress` is used only for account emails without an associated
chapter (such as admin account emails). Both configured addresses must use a
provisioned domain.

The reply-to fields are optional.

`Email:From` is no longer used.

Set your actual provisioned domains and authorized sender addresses through
configuration, environment variables (for example `Email__ProvisionedDomains__0`)
or user secrets. The existing Azure Communication Services delivery mechanism and
credentials remain unchanged; provision/authorize senders with the provider
outside the application.

Restart after changing provisioned domains. Startup rejects invalid configuration
and existing chapter addresses whose domain was removed, without silently
replacing them. Missing cached chapter senders are logged and follow the existing
notification retry/failure behavior; no other chapter or account sender is used.
This cache assumes a single application instance. Before scaling Azure App Service
to multiple instances, implement cross-instance cache synchronization.

The email sender service has `EmailClient` as a dependency, which is defined in
the `Azure.Communications.Email` namespace.  Its instantiation requires a
connection string, so this must be added to the secrets as well:

```json
"ConnectionStrings": {
  "CommunicationServiceConnectionString": ""
}
```

Ask a colleague for the connection string to Azure Communication Service.
Alternatively, you can use the `IdentityNoOpEmailSender` in the IoC container
registration for `IEmailSender<FonbecWebUser>` (but you'll have to get back
code in the `RegisterConfirmation.razor`; check git history for that, for
example in commit 934513470a789143bd45f295c400a4e82852ae18).

### Document storage (Azure Blob Storage)

Document files (letters, report cards and other documents) are stored in Azure
Blob Storage. The storage account is accessed through a `BlobServiceClient`,
which requires a connection string. Add it to the user secrets:

```json
"ConnectionStrings": {
  "BlobStorageConnectionString": ""
}
```

For local development you can run the [Azurite storage
emulator](https://learn.microsoft.com/azure/storage/common/storage-use-azurite)
and use the well-known development connection string:

```json
"ConnectionStrings": {
  "BlobStorageConnectionString": "UseDevelopmentStorage=true"
}
```

Start Azurite (for example `azurite --silent`, or via the _Azurite_ Visual
Studio Code extension). The container is created automatically on the first
upload, so no manual setup is required.

**Don't commit the connection string.** For production, ask a colleague for the
connection string to the Azure Storage account.

The remaining blob-storage settings live in `appsettings.json` (they contain no
secrets) and can be overridden per environment:

```json
"BlobStorage": {
  "ContainerName": "documents",
  "MaxFileSizeBytes": 10485760,
  "AllowedMimeTypes": [
    "text/plain",
    "application/pdf",
    "image/jpeg",
    "image/png"
  ]
}
```

There is an integration test (`BlobStorageServiceAzuriteTests`) that exercises a
real upload/download/delete round-trip against Azurite. It is **skipped
automatically** when Azurite is not reachable, so it will not fail a build that
runs without the emulator. Start Azurite before running the test suite to have
it execute.

### Password requirements

Password requirements must be configured in settings.  This is normally part of
the user secrets for local development.

```json
"Identity": {
  "Password": {
    "RequiredLength": 20,
    "RequireUppercase": true|false,
    "RequireLowercase": true|false,
    "RequireDigit": true|false,
    "RequireNonAlphanumeric": true|false
  }
}
```

Use values that make sense to you when developing locally.  In production,
strong requirements must be set.

### Lockout requirements

In order to protect against brute force attacks, these two values must be set.
Add this to your user secrets.

```json
"Identity": {
  "Lockout": {
    "DefaultLockoutTimeSpanInMinutes": 5,
    "MaxFailedAccessAttempts": 5
  }
}
```

The values above correspond to the default values used by ASP.NET Core
Indentity.

### Sign in with Google

Google is an alternate way for an **existing** user to sign in. It does not
create accounts, and it does not assign a role, chapter, or permissions. An
Admin or Coordinador still creates the user in **Alta de usuario**. The Google
account email must match that user's email.

Store the credentials outside source control. For local development, in the UI
project:

```bash
dotnet user-secrets set "Authentication:Google:ClientId" "{CLIENT_ID}" --project src/1-UI/Fonbec.Web.Ui
dotnet user-secrets set "Authentication:Google:ClientSecret" "{CLIENT_SECRET}" --project src/1-UI/Fonbec.Web.Ui
```

If those values are missing, the app starts normally and the login page does
not show the Google button.

### Sign in with Facebook

Facebook is another way for an **existing** user to sign in. It follows the
same rules as Google: it does not create accounts, and it does not assign a
role, chapter, or permissions. An Admin or Coordinador still creates the user
in **Alta de usuario**. FONBEC matches the Facebook account by **email**, not
by name or Facebook user id. That email must be the same as the provisioned
FONBEC user (comparison ignores case and surrounding spaces).

Store the credentials outside source control. For local development, in the UI
project:

```bash
dotnet user-secrets set "Authentication:Facebook:AppId" "{APP_ID}" --project src/1-UI/Fonbec.Web.Ui
dotnet user-secrets set "Authentication:Facebook:AppSecret" "{APP_SECRET}" --project src/1-UI/Fonbec.Web.Ui
```

If those values are missing, the app starts normally and the login page does
not show a Facebook button.

### Review name hints

`Review:ShowNameMismatchHints` in `appsettings.json` shows a hint under a name
list when the reviewer picks the wrong person. Leave it `false` so the review
does not reveal the correct name.

### UI localization

Spanish is the default UI language. Open `/?culture=en` for English development
or `/?culture=es` to return to Spanish, using a full page load.

### About page

The about page lists people from `src/1-UI/Fonbec.Web.Ui/Content/people.csv`.
If you contributed to the project and want to be listed as a contributor, add
a line with your data.

### Version information

The [CI/CD Pipeline](https://github.com/ignacioerrico/fonbec-web/blob/main/.github/workflows/ci-cd.yml)
creates the file `src/1-UI/Fonbec.Web.Ui/wwwroot/version.json` with release
metadata, that is read by the application.  We use [Semantic Versioning](https://semver.org/).

For local development, to see version information (displayed in the footer of
the nav bar and in the **About** page), create the file in your local
development environment with this format:

```json
{
  "version": "0.0.1",
  "commit": "495833ac833a69606bc401aac347edbf0c2ae3d7",
  "tag": "v0.0.1",
  "releasedOn": "2026-12-13T11:56:05Z"
}
```

If the `version.json` file is not found, no version information is displayed.

Each commit to `main` updates the patch version.

Use markers in your commit message to alter how the new version is determined.
If the current version is `v.1.2.3`, then:

| Marker | Resulting Version |
|---|---|
| `[skip release]` | `v.1.2.3` |
| No marker | `v.1.2.4` |
| `[version minor]` | `v.1.3.0` |
| `[version major]` | `v.2.0.0` |

Use `[skip release]` when updating documentation, for example.