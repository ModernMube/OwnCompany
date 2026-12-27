# Privacy Policy

Effective from 26 December 2026

This policy describes what data the OwnCompany program handles, where it keeps it and who it passes it on to.

## In short

- The program runs on your own machine and keeps your data there. The developer receives none of it and has no access to it.
- There are no ads, no tracking and no usage statistics in the program.
- It relies on outside services to do its work: Claude, Telegram, Gmail and Google Calendar. You connect to these with your own account or bot.
- The program sends the text of some of your letters and files to Claude so that they can be sorted. Invoices are sent with their attachments.
- If you add a code project, its files are sent to Claude as the work on it needs them.
- It reads your Gmail account, and sends a letter from it only after you approved that letter, or within the limits of a mandate you gave. It doesn't delete or change any mail.
- It writes deadlines into a Google calendar of its own. It can't see your other calendars.

## Who is responsible for the data?

You install and run the program, so you decide what data goes into it. If the General Data Protection Regulation (GDPR) applies to
your use, for example because you use the program for your business, you are the data controller. Your letters also contain other
people's personal data, and you are responsible for that too.

The developer (ModernMube) provides the program, runs no service for it and doesn't process your data.

## What data does the program handle?

| Data | What is it for? | Where is it? |
| --- | --- | --- |
| Tasks, notes, deadlines, reminders | organising the work | database on your machine |
| Messages exchanged on Telegram | answering you and remembering the conversation | database on your machine, temporarily in the relay |
| Incoming mail: sender, subject, text, attachments, time | sorting letters, registering and searching the ones that matter | database and `documents` folder on your machine |
| Files you hand over in the app or put in the `sendbox` folder of your NAS: name, content, time | registering, searching and archiving them | database and daily folder (`~/OwnCompany/Iroda`) on your machine, after closing on your NAS |
| Letters you write or approve: recipient, subject, text, time | sending and registering them | database and daily folder on your machine, then your NAS |
| The mandates you gave for sending letters: addresses, limits, times | sending letters without asking each time | database on your machine |
| Finished work you accepted | registering and archiving it | database and daily folder on your machine, then your NAS |
| Your Gmail address, your Telegram ID, the name of the bot | setting up the connections | on your machine |
| The bot token, the Google client details, the Google access and the password of the NAS | signing in | the Keychain on macOS, elsewhere a file only you can read |
| Names, pictures and instructions you give to the colleagues (the program's AI agents) | customisation | database on your machine |
| What you ask the colleagues to remember, your rules, and the guides to your writing and coding style | working the way you like it | database on your machine |
| Invoices, taxes and other payments: partner, number, amount, dates | keeping track of deadlines | database on your machine |
| Copies of the code projects you added | working on them | `code` folder on your machine until the task is closed |
| Audit log and token usage | keeping track of what happened | database on your machine |
| Error log | troubleshooting | `logs` folder on your machine |

The program never sees your Google or Claude password. You sign in to both in your browser.

On macOS the data is in the `~/Library/Application Support/OwnCompany` folder. The program doesn't encrypt this folder itself, so it's
a good idea to turn on disk encryption on your machine (FileVault on macOS).

## What data leaves your machine?

### Claude (Anthropic)

The colleagues work through the Claude Code program, on your own Claude subscription. Anthropic therefore receives what each task
needs:

- your requests and the latest part of the conversation,
- the descriptions and results of tasks, with the drafts of letters,
- the sender, subject, time, attachment names and the beginning of the text of letters waiting to be sorted,
- the name and the beginning of the text of files waiting to be sorted,
- your rules, and what's remembered and seems to matter for the task,
- if you ask for a style guide: the beginning of at most 25 letters you sent, without quoted text and long numbers, or of 8 source files from the folder
  you picked,
- the drafts you changed together with what you sent in the end, once there are a few of them, to improve the guide,
- a longer part of a letter or a file if a task is about it, or if the program has to find one,
- the text of a letter sorted as an invoice together with the text of its attachments, and the list of payments if a task is about them,
- of the code projects you added: names of files, the files needed for a task, and the output of the check command,
- questions that need research, and the text of the web pages opened for them.

The contents of attachments are only sent if the letter is an invoice. Of files it sends the text it can read from text, PDF, Word (docx) and Excel (xlsx)
files, and only the name of any other. Letters that Gmail put under Promotions, Social or Forums are
neither downloaded nor sent to Claude.

How long Anthropic keeps the data, and whether it uses it to improve its models, depends on the type and the privacy settings of your
Claude account. You can check these in Claude's settings. Claude Code itself may also send operational data to Anthropic.

[Anthropic's privacy policy](https://www.anthropic.com/legal/privacy)

### The web

For research, Claude's own web search is used, so the search words go to Anthropic and its search provider. The colleague is told not to put private details into
them, but the program can't check that. The pages found are opened from your machine, so those sites see your IP address, as with any browser. No cookies are kept.

### Telegram

If you set up Telegram, the messages between you and your bot pass through Telegram's servers. Notifications can include the subjects
and recipients of letters and the titles of tasks, and the names of files. They also include the partner, number, amount and deadline of payments. Conversations with bots are not end-to-end encrypted, so don't write passwords or other secrets in
them. The program only processes messages from the owner and drops those from anyone else.

[Telegram's privacy policy](https://telegram.org/privacy)

### Gmail (Google)

If you connect your mailbox, the program asks for permission to read it (`gmail.readonly`) and to send mail from it (`gmail.send`). It downloads incoming mail starting
from two days before the connection was made, except what Gmail put under Promotions, Social or Forums. Letters that Brigi
sorts as news or ads are deleted from your machine right after that. Only their Gmail ID, their time and your Gmail address are kept, so
that they aren't downloaded again. A letter you sort as news or an ad yourself only disappears from the list.

A letter is sent only after you press the send button for it, with the recipient, subject and text you see there. The exception is if you give a mandate: until it
expires or you revoke it, letters you asked for that fit its limits are sent without that, and you can read them in the Iroda afterwards. Every letter goes out through Gmail, so it's also
among the sent letters of your account. If it isn't certain whether a letter went out, the program looks for it among your recently sent letters.

If you ask for a style guide, it reads your latest sent letters. These aren't stored, only the guide made from them.

The program uses data from Gmail only to register, sort, search, answer and send letters, to learn your style if you ask for it, and for the tasks related to them. It doesn't use this data
for advertising and doesn't sell it. The data leaves your machine only as described above, to Claude and Telegram.

### Google Calendar

If you allow it at the sign-in, the program makes a calendar called "OwnCompany határidők" in your Google account, and writes the title and the
deadline of open tasks into it. A title can contain the subject of a letter or the name of a file, for payments the partner, the number and the amount. The permission it asks for
(`calendar.app.created`) only covers calendars it made itself. It never invites anybody to these events.

[Google's privacy policy](https://policies.google.com/privacy)

### Your NAS

If you set one up, documents are copied to the shared folder you gave, over your home network. The program only accepts private network
addresses. It takes files out of the `sendbox` folder there, and deletes them from it once they're safely on your machine. Who else can open the
shared folder depends on the settings of the NAS.

### Your own server

You can also run the relay, the part that forwards messages, on your own server. In that case your Telegram messages and the reminders
for the next two weeks are stored there as well. The connection between your machine and the server is encrypted with SSH. You are
responsible for the server and for your choice of hosting provider.

Anthropic, Google and Telegram may process data outside the European Economic Area, for example in the United States. Their own
policies give the details.

## How long is the data kept?

- **On your machine:** tasks, letters, conversations and the audit log stay until you delete them. The program doesn't delete any of
  them by itself, except the letters Brigi sorts as news or ads.
- **Memory:** temporary notes are forgotten after 14 days without use, everything else when you say so. Forgotten entries are deleted 30 days
  later. Your rules are an exception, their old versions are kept.
- **Files:** a day after a document is closed, its file moves to the NAS and is deleted from your machine. Its text stays in the database for the
  search. Without a NAS files stay on your machine. The program never deletes anything from the `inbox` and `outbox` folders.
- **In the calendar:** deadlines of finished tasks stay there with a tick, those of rejected ones are deleted.
- **In the relay:** the text of delivered messages is deleted after 7 days by default. The ID and time of sent messages are kept, so
  that nothing goes out twice.
- **Error log:** files for at most 30 days are kept.
- **At the outside services:** as set out in their own policies.

## How can you delete your data?

- **Disconnecting Gmail:** use the "Leválasztom a postafiókot" (Disconnect the mailbox) button in the settings ("Beállítások"). The
  program then deletes its access and asks Google to revoke it too. You can check this in your
  [Google Account](https://myaccount.google.com/connections). Letters that were already downloaded stay on your machine.
- **Memory:** open the entry in the Memória room and press "Elfelejtjük" (Forget it), or send `/felejt` and its number on Telegram.
- **Mandate:** "Visszavonom" (Revoke) in the app or `/visszavon` on Telegram ends it at once. That it existed stays in the database.
- **Calendar:** delete the "OwnCompany határidők" calendar in Google Calendar. While the calendar access is on, the program makes a new
  one, so disconnect the mailbox first.
- **NAS:** the "Leválasztom a NAS-t" (Disconnect the NAS) button deletes the password. Documents on the NAS can be deleted there.
- **Deleting all local data:** stop the company with the "Leállítás" (Stop) button, then delete the data folder and `~/OwnCompany`. On macOS, also delete
  the entries named `OwnCompany` from the Keychain.
- **Your own server:** stop the service, then delete its database (`/var/lib/owncompany-relay`) and its settings
  (`/etc/owncompany-relay.env`).
- **Outside services:** you can delete the data they hold in your own account or by asking them.

The program currently has no way to permanently delete a single letter or task.

## Artificial intelligence

Letters and tasks are processed by artificial intelligence, so the sorting, a summary or a deadline can be wrong. Check anything
important in the original letter. The same goes for the drafts of letters, so read them before you send them, keep in mind that under a mandate nobody reads them before they go, and for code, the answers of the research and
the amounts of invoices. The program doesn't send mail without your approval or mandate, and doesn't publish anything or make payments in your name.

## Rights

Where the GDPR applies, the people whose data is processed can ask for information, access, correction, deletion, restriction and data
portability, and can object to the processing. If your letters contain somebody else's data, they can turn to you with such a request.
For data held by an outside service, contact that service.

Complaints can be made to the data protection authority of your country. In Hungary this is the
[National Authority for Data Protection and Freedom of Information (NAIH)](https://www.naih.hu).

## Changes and contact

If the way the program handles data changes, this policy will be updated. Earlier versions can be found in the history of the repository.

For questions, the developer can be reached on [GitHub](https://github.com/ModernMube). Please don't put personal data in a public issue.
