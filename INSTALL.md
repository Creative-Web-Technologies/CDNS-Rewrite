# Installing CDNS on one Windows 11 PC

This guide installs CDNS for testing on a single PC. You open it on that PC only, at
`http://localhost`, in Chrome or Edge. It does not need a certificate.

It is **not** a guide for a real server. A real server needs HTTPS, email and new secrets.

## What you should have

- The package folder, which contains:
  - `api`: the application, with the web pages inside it
  - `database.dump`: the database, with test data
  - `INSTALL.md`: this file
- Sent to you separately, never inside the package:
  - the **subscription secret**
  - the **Turnstile secret key** (Turnstile is the "are you human" check on the sign-in pages)
  - a user name and password to sign in with

You need an administrator account on the PC, and the PC needs internet access.

Run every command below in **Command Prompt, opened with "Run as administrator"**.

## 1. Install the required software

Do this in order.

1. **IIS** (the Windows web server). Open "Turn Windows features on or off", tick
   **Internet Information Services**, and press OK. Leave "WebDAV Publishing" unticked: it can
   block saving and deleting.
2. **.NET 10 Hosting Bundle**, from <https://dotnet.microsoft.com/download/dotnet/10.0>. Under
   "ASP.NET Core Runtime", choose **Hosting Bundle**. Install it *after* IIS.
3. **PostgreSQL 18**, from <https://www.postgresql.org/download/windows/>. Keep port 5432. Write
   down the password you choose for the `postgres` user.
4. Restart the PC.

Then check that this PC is not set up as a developer PC:

```bat
echo %ASPNETCORE_ENVIRONMENT%
```

It must print `%ASPNETCORE_ENVIRONMENT%` or `Production`. If it prints `Development`, remove that
environment variable from Windows first. In Development, CDNS adds test accounts to the database.

## 2. Copy the files

1. Copy the `api` folder to `C:\CDNS\api`.
2. Copy `database.dump` to `C:\CDNS\database.dump`.
3. Create the folders CDNS writes to:

```bat
mkdir C:\CDNS\data\keys
mkdir C:\CDNS\data\profile-images
mkdir C:\CDNS\api\App_Data
```

## 3. Create the database

```bat
cd /d "C:\Program Files\PostgreSQL\18\bin"
createuser -h localhost -U postgres --pwprompt cdns_app
createdb -h localhost -U postgres -O cdns_app cdns
pg_restore -h localhost -U cdns_app -d cdns --no-owner --no-privileges --exit-on-error C:\CDNS\database.dump
```

- The first command asks for a **new** password for `cdns_app` twice, then for the `postgres`
  password. Do not use `;` or `"` in the new password. Write it down for the next step.
- The second asks for the `postgres` password. The third asks for the `cdns_app` password.
- No message after `pg_restore` means it worked.

`database.dump` holds account data. Delete it from the PC when everything works.

## 4. Fill in the settings

1. In `C:\CDNS\api`, copy `appsettings.Production.example.json` and name the copy
   `appsettings.Production.json`.
2. Open the copy in Notepad and fill in these three values:

| Setting | What to put there |
|---|---|
| `ConnectionStrings` > `Default` | Add the `cdns_app` password straight after `Password=` |
| `Cdns` > `MemberSubscriptionSecret` | The subscription secret, exactly as you received it |
| `Turnstile` > `SecretKey` | The Turnstile secret key |

Leave everything else as it is. `Ereg` stays empty and `Smtp` stays off for this test.

In this file, every `\` in a folder name is written twice: `C:\\CDNS\\data\\keys`.

The subscription secret must be the one you received. With any other value CDNS starts, but members
cannot use the subscriptions in the test data.

## 5. Create the website

```bat
cd /d %windir%\system32\inetsrv
appcmd add apppool /name:CDNS /managedRuntimeVersion:"" /processModel.idleTimeout:00:00:00
appcmd add site /name:CDNS /physicalPath:"C:\CDNS\api" /bindings:"http/127.0.0.1:80:,http/[::1]:80:"
appcmd set app "CDNS/" /applicationPool:CDNS
appcmd set site "Default Web Site" /serverAutoStart:false
appcmd stop site "Default Web Site"
```

- The two addresses, `127.0.0.1` and `[::1]`, both mean "this PC only". Other computers cannot open
  the site.
- Do not add an `https` binding. CDNS would then send you to an address that has no certificate.
- The last two commands stop the sample site that comes with IIS, because it uses the same port.

## 6. Give the website access to its folders

```bat
icacls C:\CDNS\api /grant "IIS AppPool\CDNS:(OI)(CI)RX"
icacls C:\CDNS\api\App_Data /grant "IIS AppPool\CDNS:(OI)(CI)M"
icacls C:\CDNS\data /inheritance:r /grant "Administrators:(OI)(CI)F" "SYSTEM:(OI)(CI)F" "IIS AppPool\CDNS:(OI)(CI)M"
icacls C:\CDNS\api\appsettings.Production.json /inheritance:r /grant "Administrators:F" "SYSTEM:F" "IIS AppPool\CDNS:R"
```

The last two lines stop other Windows users from reading the keys, the photos and the settings file.

Then start the site:

```bat
cd /d %windir%\system32\inetsrv
appcmd recycle apppool CDNS
appcmd start site CDNS
```

"Already started" is fine.

## 7. Check that it works

Always type `localhost`. The PC's name or `127.0.0.1` will not work.

1. Open `http://localhost/health`. It should say `Healthy`. This shows that the application runs. It
   does not test the database.
2. Open `http://localhost/login` (members) or `http://localhost/AdminLogin` (administrators) and
   sign in. This does test the database.
3. Open any page inside, then press F5. The same page should come back.
4. Upload a profile photo, then sign out.
5. Open `http://localhost/api/nothing`. It should show a "404" or "not found" page.

## What does not work in this test

**Because there is no email:**

- New members cannot sign up.
- "Forgot password" says a code was sent, but no email arrives.
- Members who turned on the sign-in code cannot sign in, and nobody can turn it on.
- New employee accounts cannot be activated.

An administrator with the right permission can still set a new password for a member.

**Because eReg is not connected:**

- A company Master who has never signed in before cannot do so. They are told to try again later.
  Masters who are already active sign in as usual.

**Because the background service (Worker) is not in this package:**

- No new customs data arrives from ASYCUDA, and nothing is completed automatically. You see only
  the data that is in `database.dump`.

## If something goes wrong

Errors are in **Event Viewer** > Windows Logs > Application.

| What you see | Likely reason |
|---|---|
| "HTTP Error 500.19" | The Hosting Bundle is missing, or was installed before IIS. Install it again, then restart. |
| "HTTP Error 500.30" | CDNS stopped while starting. Event Viewer gives the reason: usually an empty setting, a mistake in `appsettings.Production.json`, or no access to `C:\CDNS\data`. |
| `/health` works, but signing in gives an error | The database password is wrong, or PostgreSQL is not running (check in "Services"). |
| "Bad Request - Invalid Hostname" | The address is not `localhost`. |
| The human check does not appear, or always fails | The PC cannot reach `challenges.cloudflare.com`, or the Turnstile secret key is wrong. |
| Signed out again straight after signing in | The address is not `localhost`, or the browser is not Chrome or Edge. |
| "Not found" on `http://localhost` itself | `C:\CDNS\api\wwwroot\index.html` is missing. Copy the `api` folder again, then recycle the pool. |

After you change `appsettings.Production.json`, run
`%windir%\system32\inetsrv\appcmd recycle apppool CDNS`.

## Installing a newer version later

Your settings, photos and keys are not in the package, so a new version does not contain them. The
steps below keep them. Unzip the new package to `C:\CDNS-new` first.

**1. Stop the site and make a backup.**

```bat
%windir%\system32\inetsrv\appcmd stop site CDNS
%windir%\system32\inetsrv\appcmd stop apppool CDNS
mkdir C:\CDNS-backup
robocopy C:\CDNS C:\CDNS-backup /E
"C:\Program Files\PostgreSQL\18\bin\pg_dump" -h localhost -U cdns_app -d cdns -Fc -f C:\CDNS-backup\cdns.dump
```

The backup holds secrets and account data. Keep it somewhere only administrators can read, and use a
new folder name each time.

**2. Copy the new files.** Use this command exactly. It removes old files, and the last part protects
the administrator photos (`App_Data`) and your settings.

```bat
robocopy C:\CDNS-new\api C:\CDNS\api /MIR /XD App_Data /XF appsettings.Production.json
```

**3. Update the database, only if the new package has a file named `database-update.sql`.**

```bat
"C:\Program Files\PostgreSQL\18\bin\psql" -h localhost -U cdns_app -d cdns -v ON_ERROR_STOP=1 -f C:\CDNS-new\database-update.sql
```

Never load `database.dump` again. It would not update your data.

**4. Compare the settings.** If the new `appsettings.Production.example.json` has a setting that your
`appsettings.Production.json` does not, add it.

**5. Start the site**, then repeat step 7 of the installation.

```bat
%windir%\system32\inetsrv\appcmd start apppool CDNS
%windir%\system32\inetsrv\appcmd start site CDNS
```

**To go back to the old version:** stop the site, then copy the old files back:

```bat
robocopy C:\CDNS-backup\api C:\CDNS\api /MIR
```

If you ran `database-update.sql`, the old database is needed too. Ask the developer before you
restore it.
