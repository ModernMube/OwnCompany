# OwnCompany

A small company run by software agents. The owner talks to Szintia on Telegram, she passes the work on.
Ádám hands the tasks out and checks them, and what gets done lands in the owner's office in the desktop app.
Brigi is the secretary: she registers every document that comes in or goes out and keeps the archive. Phases 0 to 6 of the plan are in.
Veronika writes, Lajos looks things up, Bálint codes, Zsuzsa keeps the books. A letter only goes out after the owner approved it in the Iroda or if it fits the mandate they gave Szintia, and nothing in here can publish anything yet.

| Project | Runs on | Job |
| --- | --- | --- |
| `OwnCompany.Core` | both | shared models and the SQLite helper |
| `OwnCompany.Relay` | VPS | receives and stores Telegram messages, sends replies and reminders |
| `OwnCompany.Worker` | main machine | task list, audit log, scheduler, mailbox, outgoing gate, registry, archive, and the agents |
| `OwnCompany.App` | main machine | the owner's window: Iroda (what waits for a decision), Munkaterület (who does what), Iktató (every incoming and outgoing document), Memória (what the company remembers) and Pénzügy (what has to be paid) |

A message is confirmed to Telegram only after the relay saved it, and marked delivered on the VPS only after the
worker saved it as a task. The chat id + message id pair is unique in the task list, so a resend changes nothing.
Replies can go out twice if the VPS dies in the instant between sending and noting it down.

The app talks to the worker over `worker.sock` in the data folder, no network port is opened. The one exception is
the sign-in to Google, which needs a local port for the few minutes until the browser comes back. Closing the window
only hides it in the tray, and the worker goes on without it.

A task that fails twice becomes a question in the office.

## Build and test

```bash
dotnet test --solution OwnCompany.slnx
```

The tests start the real relay and worker against fake Telegram, Gmail and Claude servers, no keys needed.
They need `python3` for the stand-in of the Claude Code program.
Set `SCREENSHOTS=<folder>` to save what the window looked like.

The portraits in `src/Assets` are built into the app as they are. After replacing one, just build again.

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
3. Gmail and the calendar: can wait too. See below.
4. The archive on a NAS: can wait as well, documents stay on this machine until then.

The bot token, the Google client, the Google sign-in and the NAS password go into the macOS Keychain (`OwnCompany`), on other systems into a file only the user can read. The setup
can be opened again with the Beállítások button. The subscription is for the owner's own use: a version made for others
would need API keys.

The worker keeps its data in `~/Library/Application Support/OwnCompany` on macOS. A `worker.json` there overrides
`appsettings.json`, so personal settings stay out of the repo. Quitting from the tray menu can leave the company working or
stop it as well. The Leállítás button in the window stops both.

## Letters

Google wants every program to have its own client. The Gmail card in the setup leads through it: a project in the Google Cloud
Console, the Gmail API and the Google Calendar API turned on, an app for the owner's own use, and a client of the type Desktop app. The downloaded JSON is picked
in the app, then comes the sign-in in the browser. An External app has to be published too: while it is in Testing, Google
[ends the sign-in after 7 days](https://developers.google.com/identity/protocols/oauth2#expiration).

Of the mailbox the program asks for `gmail.readonly` and `gmail.send`, so it can't delete or label anything. The sorting is kept in our own registry.
Who signed in before sending existed has to do it once more, until then the letters can be written but not sent.

The worker looks into the mailbox every `MailMinutes` (10), starting from the moment of the sign-in. What Gmail put
under Promotions, Social or Forums isn't downloaded at all. The rest goes to Brigi ten at a time, and she has no tools while reading
them, so a letter can't make her do anything. News and ads are dropped after that, only their Gmail id stays so they don't come in
again. The others get a number like `B-2026/0001`, with the whole mail in `documents` in the data folder.
A letter and its attachments are one document.
Letters that need a reply or some action, and those with a deadline, get onto the owner's desk, and a reminder comes a day before the
deadline. The kind can be changed in the Iktató, Brigi is told about it at that sender's next letter. `/ma` on Telegram lists
what waits for the owner, also without a model.

## Sending a letter

Veronika writes the draft, Ádám checks it and puts it on the owner's desk as a letter: recipient, subject, text. All three can be changed in the
Iroda, and the owner can write one alone too. An address has to come from the owner's words, the memory or the registry, a made-up one is refused. A
draft nobody touched for 72 hours is mentioned once by Szintia.

Without a mandate (below) the Elküldöm button is the only approval there is. No agent has a tool for it, and it can't be done from Telegram. What was on the screen at that moment gets a
`K-` number and is sealed, triggers in the database (`CompanyDb.cs`) don't let it change. `Mail/OutboundGate.cs` sends it, and that's the only place where anything
leaves from. An answer goes into the conversation of the original letter.

If Google refuses the letter, it comes back to the desk with the reason. If it isn't clear whether it went out (a timeout, a crash), the gate looks among the sent
letters, a few times `SentCheckSeconds` (15) apart. It never sends the same approval twice: a letter it can't find comes back too, and the owner decides.

Attachments and copies (cc) can't be sent yet.

### Mandates

The owner can let Szintia send letters without the button, in the settings: only replies or new letters too, to the addresses given (or if none is given, to
anybody the owner has already sent a letter to from here), for at most 30 days, and at most 20 a day. `/megbizas 7` on Telegram gives the narrowest one, replies to known partners
for 7 days, 5 a day. There's one mandate at a time. "Visszavonom" in the app or `/visszavon` on Telegram ends it at once, and a letter that hasn't left yet comes back to the desk.

It only replaces the last step: nobody answers a letter unless the owner asked for it. `Storage/MandateStore.cs` decides with plain rules, no model has a say in it and
no agent has a tool to give one. The letter waits in the Iroda like before, with the reason, if it has more than one recipient, goes elsewhere than
where the letter came from, has something missing, may have a password or a bank account number in it, was on the owner's desk already, or if that letter was answered once. Ádám can hold one back too, he can't let one through. The
gate and the database check again that the mandate is alive before the letter leaves. What was sent shows up in the Iroda afterwards, with the full text.

## Memory

The rules of the memory are kept by `Storage/MemoryStore.cs` and by triggers in the database, not by prompts. There are three levels:

| Level | What | Who can write it | When does it go |
| --- | --- | --- | --- |
| Szabály (Core) | rules for everybody or for one colleague, in every prompt, 2000 characters in all | the owner | the owner withdraws it, all its versions stay |
| Tartós (LongTerm) | facts, habits, corrections, style guides | the owner, or Szintia from the owner's message | only when the owner says so |
| Átmeneti (ShortTerm) | what matters for some days | same | after 14 days without use |

What's forgotten can be brought back for 30 days. A text is never rewritten, a new version takes the place of the old one. A short-term note used in 5
tasks within 30 days is offered to be kept. Rules are always sent to the colleague, of the rest only what a full-text search finds for
the task, the owner's habits, and the latest few.

Only Szintia has a tool for saving, and it stops working in a run once she has looked at tasks, those can hold a stranger's words. The program adds
to her answer what was saved. Passwords, keys, card and account numbers are refused, also from the owner. These commands are carried out without a model:
`/memoria` (list), `/szabaly` (new rule, or `/szabaly #12` and a new text), `/felejt 12`, `/megjegyez 12` (keep for good).

Style guides are made with the Stílus tanulása button in the Memória: Veronika's from at most 25 sent letters, Bálint's from 8 source files of a folder.
A guide lands in the Iroda and is only used once it's accepted. After 3 letters where the owner changed the draft, Veronika makes a better version by herself.

## Changing a task that's being worked on

The owner can say what's different at the task on the Munkaterület page, or to Szintia, who passes it on with `work_change`. The change goes to Ádám's task, before anything else
in his queue and even if the plan is tight. He stops with `work_stop` whoever works for nothing by then, and gives the work out again. Every desk looks once a second if its task is
still its own (`WorkStore.IsTakenAway`), if not, the Claude Code process is killed. A task thrown away or closed ends the runs under it the same way.
Bálint goes on from the code he had, the others start over.

## Research

Lajos searches with Claude Code's own `WebSearch` and opens pages with a tool of ours (`Web/WebReader.cs`). His answer is put together by the program from
statements that each have a source: the page was opened in that run, the quote is on it word for word, and every number of the statement is in the
quote. Whatever else he writes is dropped, and without a single proven statement the answer is that he can't tell. What the program can't check is if the
quote really means what the statement says, and if the page is official enough, so the quotes are shown under the answer.

Only addresses from the search results, the task, or an opened page can be opened, and none on the home network. There's no browser behind it, pages
that need scripts can't be read.

## Code

Bálint works on the git repositories the owner added in the setup. Every task gets its own copy with a branch in the `code` folder of the data folder (`Code/CodeRoom.cs`),
made from the last commit, so ignored and uncommitted files never get there. The copy is deleted when the task is closed.

He can run one thing, the check command the owner gave for the project (`dotnet test`, for example), as often as he wants. `Code/Sandbox.cs` walls it in with macOS'
`sandbox-exec`: it can write only into the copy and a temp folder, can't read the owner's folders except the package caches, and has no network. So packages that aren't
in the cache yet can't be restored, and a `node_modules` that isn't in the repository isn't there. On other systems nothing is run. It stops after `CheckTimeoutMinutes` (10) or above
`CheckMemoryMb` (8192, looked at twice a second), and whatever it left running is stopped at the end.

The files he made can be downloaded from the task in the Iroda into any folder, one by one or all at once (`Files/WorkFiles.cs`). So can the documents Brigi
brings out. Nobody writes paths to the owner, Ádám's posts with a path of our own folders in them are refused. Closing the task deletes the copy, so the app
warns if nothing was downloaded or taken over.

The changes are shown in the Iroda, with how the last check went according to the program. "Átveszem a kódot" puts them into the owner's repository as a new branch,
`feladat-12`. The branch the owner is on and the files there aren't touched, and nothing is pushed.

## Invoices

What Brigi sorts as an invoice goes to Zsuzsa by itself, with its readable attachments. She writes it into the books (`Storage/BillBook.cs`), and the program
checks that the number, the amount and the dates are really in the document. If she can't tell something, she asks in the Iroda. The same invoice only gets in once. A scanned
invoice has no text in it, so that becomes a question too. Taxes and other payments can be told to Szintia, or written in on the Pénzügy page.

Szintia reminds three days before a deadline and on the day after it, and the deadlines are in the Google calendar as well. `/szamlak` on Telegram lists what's
open, without a model. Nobody here can pay: the owner pays, and marks it on the Pénzügy page. Invoices registered before this existed aren't in the books,
ask for them by their number.

## Documents

Everything in the Iktató has a number (`B-` for incoming, `K-` for outgoing), a type, a status, and somebody who has it at the moment.
The status follows the tasks, by triggers in the database (`CompanyDb.cs`): waiting until the owner says what to do with it, processing while
there's work on it, closed when all its tasks are. The owner can close or reopen it by hand. A finished piece of work the owner accepts in the
Iroda becomes an outgoing document.

Files come in through the Iktató or through the NAS. They get a number right away and go into the folder of the day,
`~/OwnCompany/Iroda/2026-12-25` (`OfficePath` changes the first part). Brigi reads the beginning and writes a sentence about it. The search looks
into text, PDF, docx and xlsx files, anything else can be found by its name. The very same file isn't registered twice.

The archive is a shared folder on a NAS in the home network, over SMB 2 or 3. Its address, share, user and password are in the setup, and
only private addresses are accepted. There are three folders in it, made by the program if they're missing:

- `sendbox`: whatever is put here gets registered as an incoming document. It's looked at every minute (`NasSeconds`), and a file is only taken
  once it stopped changing.
- `inbox` and `outbox`: the archive of incoming and outgoing documents, by year and month. A document gets here a day after it was closed
  (`ArchiveHours`).

No agent has a hand in copying and deleting, that's all in `Files/FileRoom.cs`. A file is only deleted after its copy was read back and
turned out to be the same. If the NAS is away, everything stays where it is, and Szintia says so after a day.

An archived document can be asked back, in the Iktató or from Szintia. A copy goes into the folder of the day and is deleted a day later. If it
was changed meanwhile, the owner is asked first.

Deadlines of open tasks are copied into a Google calendar the program makes for itself (`calendar.app.created`, the owner's other calendars
can't be seen with that). It goes one way only: a change made in the calendar doesn't come back. Who signed in before this existed has to do it once more.

## Changing a colleague

A click on a card in the Munkaterület opens that colleague's file. Name, photo, model, effort and prompt can be changed there,
from the next task on. The company's rules are shown but can't be edited: they describe the tools and how a run has to end,
the program would break without them. They live in `StaffList.cs`, what the owner changed is in the `StaffFiles` table.
Models are the ones a subscription runs without extra credits.

When the app needs something new from the worker, raise `CompanyPaths.ApiVersion`, then an older running worker gets replaced.

## Staying within the Claude plan

The worker follows the 5-hour and the weekly limit of the plan: every run reports them, and in between it asks Claude Code's
`/usage` every 5 minutes, which costs no tokens. Past `FiveHourStop` (80%) or `WeeklyStop` (80%) only these get started: urgent
tasks, tasks due before the refill or within two hours after it, and Szintia's answers to the owner. Everything else moves to
the time of the refill. Both numbers can be changed in `worker.json`. `/keret` on Telegram tells where the plan stands.
The tokens each colleague used are counted too, but that stops nothing.

## Why there's no Rust in it

The plan left room for Rust where a measurement asks for it. On the owner's machine a Keychain lookup takes about 15 ms and starting the sandbox about 11 ms. The largest
project has 966 files, a search in it takes 0.03 s, so there's nothing for a file watcher or an index to speed up either. If that changes, this is worth another look.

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
