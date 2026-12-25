# OwnCompany

A small company run by software agents. The owner talks to Szintia on Telegram, she passes the work on.
Ádám hands the tasks out and checks them, and what gets done lands in the owner's office in the desktop app.
Brigi reads the owner's mailbox and sorts what comes in. Phases 0, 1 and 2 of the plan are in. Nothing in here can publish or send
mail yet, that comes with its own gate in phase 3.

| Project | Runs on | Job |
| --- | --- | --- |
| `OwnCompany.Core` | both | shared models and the SQLite helper |
| `OwnCompany.Relay` | VPS | receives and stores Telegram messages, sends replies and reminders |
| `OwnCompany.Worker` | main machine | task list, audit log, scheduler, mailbox, and the agents: Szintia, Ádám, Brigi, Veronika |
| `OwnCompany.App` | main machine | the owner's window: Iroda (what waits for a decision), Munkaterület (who does what) and Iktató (the letters that matter) |

A message is confirmed to Telegram only after the relay saved it, and marked delivered on the VPS only after the
worker saved it as a task. The chat id + message id pair is unique in the task list, so a resend changes nothing.
Replies can go out twice if the VPS dies in the instant between sending and noting it down.

The app talks to the worker over `worker.sock` in the data folder, no network port is opened. The one exception is
the sign-in to Google, which needs a local port for the few minutes until the browser comes back. Closing the window
only hides it in the tray, and the worker goes on without it.

A task that fails twice becomes a question in the office. Bálint, Zsuzsa and Lajos are not working yet.

## Build and test

```bash
dotnet test --solution OwnCompany.slnx
```

The tests start the real relay and worker against fake Telegram, Gmail and Claude servers, no keys needed.
They need `python3` for the stand-in of the Claude Code program.
Set `SCREENSHOTS=<folder>` to save what the window looked like.

The portraits in `src/Assets` are cut out of their background for the app. After replacing one, run this on a Mac:

```bash
swift tools/cut-faces.swift src/Assets src/OwnCompany.App/Assets/Faces
```

## Run it on one machine

```bash
dotnet run --project src/OwnCompany.App
```

The app starts the worker by itself and leads through the setup on the first run:

1. Claude: the agents run in [Claude Code](https://code.claude.com/docs/en/setup), signed in with the owner's own subscription.
   The app opens the sign-in in the browser. API keys and Console sign-ins on the machine are hidden from it on purpose,
   and a run is stopped if it would go past the plan's limit for extra money.
2. Telegram: create a bot with [@BotFather](https://t.me/BotFather) and paste its token. Then send the bot the code the app
   shows, that's how it learns who the owner is. This step can wait, tasks can be given in the app too.
3. Gmail: can wait too. See below.

The bot token, the Google client and the Gmail sign-in go into the macOS Keychain (`OwnCompany`), on other systems into a file only the user can read. The setup
can be opened again with the Beállítások button. The subscription is for the owner's own use: a version made for others
would need API keys.

The worker keeps its data in `~/Library/Application Support/OwnCompany` on macOS. A `worker.json` there overrides
`appsettings.json`, so personal settings stay out of the repo. Quitting from the tray menu can leave the company working or
stop it as well. The Leállítás button in the window stops both.

## Letters

Google wants every program to have its own client. The Gmail card in the setup leads through it: a project in the Google Cloud
Console, the Gmail API turned on, an app for the owner's own use, and a client of the type Desktop app. The downloaded JSON is picked
in the app, then comes the sign-in in the browser. An External app has to be published too: while it is in Testing, Google
[ends the sign-in after 7 days](https://developers.google.com/identity/protocols/oauth2#expiration).

The program only asks for `gmail.readonly`, so it can't send, delete or label anything. The sorting is kept in our own registry.

The worker looks into the mailbox every `MailMinutes` (10), starting from the moment of the sign-in. What Gmail put
under Promotions, Social or Forums isn't downloaded at all. The rest goes to Brigi ten at a time, and she has no tools while reading
them, so a letter can't make her do anything. News and ads are dropped after that, only their Gmail id stays so they don't come in
again. The others get a number like `B-2026/0001`, with the whole mail in `documents` in the data folder.
Letters that need a reply or some action, and those with a deadline, get onto the owner's desk, and a reminder comes a day before the
deadline. The kind can be changed in the Iktató, Brigi is told about it at that sender's next letter. `/ma` on Telegram lists
what waits for the owner, also without a model.

## Changing a colleague

A click on a card in the Munkaterület opens that colleague's file. Name, photo, model, effort and prompt can be changed there,
from the next task on. The company's rules are shown but can't be edited: they describe the tools and how a run has to end,
the program would break without them. They live in `StaffList.cs`, what the owner changed is in the `StaffFiles` table.
Models are the ones a subscription runs without extra credits.

When the app needs something new from the worker, raise `CompanyPaths.ApiVersion`, then an older running worker gets replaced.

## Staying within the Claude plan

The worker follows the 5-hour and the weekly limit of the plan: every run reports them, and in between it asks Claude Code's
`/usage` every 5 minutes, which costs no tokens. Past `FiveHourStop` (80%) or `WeeklyStop` (90%) only these get started: urgent
tasks, tasks due before the refill or within two hours after it, and Szintia's answers to the owner. Everything else moves to
the time of the refill. Both numbers can be changed in `worker.json`. `/keret` on Telegram tells where the plan stands.

## Put the relay on the VPS

1. `dotnet publish src/OwnCompany.Relay -c Release -r linux-x64 --self-contained -p:PublishSingleFile=true -o publish`
2. Copy `publish/` to `/opt/owncompany-relay`, and `deploy/owncompany-relay.service` to `/etc/systemd/system`.
3. Create the system user `ownco-relay` for the service, and a separate login user `ownco` for the tunnel.
4. Put the secrets into `/etc/owncompany-relay.env`, readable by root only:
   ```
   Relay__BotToken=...
   Relay__OwnerChatId=...
   ```
5. `systemctl enable --now owncompany-relay`
6. SSH: key login only, passwords off, and only the SSH port open in the firewall. The relay itself listens on loopback.
7. On the main machine: `ssh-keygen -t ed25519 -f ~/.ssh/owncompany_relay`, add the public key to `ownco` on the VPS,
   then connect once by hand to check and accept the host key.
8. Set `Company:Relay:SshHost` in `worker.json`. The worker opens the tunnel by itself from then on.

Only one process may poll a bot token. Once `SshHost` is set, the worker no longer runs its own relay, so set it and restart
the worker before starting the one on the VPS. The owner's chat id is `OwnerId` in `setup.json` in the data folder.
