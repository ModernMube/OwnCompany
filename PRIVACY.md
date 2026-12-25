# Privacy Policy

Effective from 25 December 2026

This policy describes what data the OwnCompany program handles, where it keeps it and who it passes it on to.

## In short

- The program runs on your own machine and keeps your data there. The developer receives none of it and has no access to it.
- There are no ads, no tracking and no usage statistics in the program.
- It relies on outside services to do its work: Claude, Telegram and Gmail. You connect to these with your own account or bot.
- The program sends the text of some of your letters to Claude so that they can be sorted.
- It can only read your Gmail account. It doesn't send, delete or change any mail in it.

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
| Your Gmail address, your Telegram ID, the name of the bot | setting up the connections | on your machine |
| The bot token, the Google client details and the Gmail access | signing in | the Keychain on macOS, elsewhere a file only you can read |
| Names, pictures and instructions you give to the colleagues (the program's AI agents) | customisation | database on your machine |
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
- the descriptions and results of tasks,
- the sender, subject, time, attachment names and the beginning of the text of letters waiting to be sorted,
- a longer part of a letter if a task is about it, or if the program has to find a letter.

The program doesn't send the contents of attachments. Letters that Gmail put under Promotions, Social or Forums are
neither downloaded nor sent to Claude.

How long Anthropic keeps the data, and whether it uses it to improve its models, depends on the type and the privacy settings of your
Claude account. You can check these in Claude's settings. Claude Code itself may also send operational data to Anthropic.

[Anthropic's privacy policy](https://www.anthropic.com/legal/privacy)

### Telegram

If you set up Telegram, the messages between you and your bot pass through Telegram's servers. Notifications can include the subjects
of letters and the titles of tasks. Conversations with bots are not end-to-end encrypted, so don't write passwords or other secrets in
them. The program only processes messages from the owner and drops those from anyone else.

[Telegram's privacy policy](https://telegram.org/privacy)

### Gmail (Google)

If you connect your mailbox, the program only asks for permission to read it (`gmail.readonly`). It downloads incoming mail starting
from two days before the connection was made, except what Gmail put under Promotions, Social or Forums. Letters that Brigi
sorts as news or ads are deleted from your machine right after that. Only their Gmail ID, their time and your Gmail address are kept, so
that they aren't downloaded again. A letter you sort as news or an ad yourself only disappears from the list.

The program uses data from Gmail only to register, sort and search letters, and for the tasks related to them. It doesn't use this data
for advertising and doesn't sell it. The data leaves your machine only as described above, to Claude and Telegram.

[Google's privacy policy](https://policies.google.com/privacy)

### Your own server

You can also run the relay, the part that forwards messages, on your own server. In that case your Telegram messages and the reminders
for the next two weeks are stored there as well. The connection between your machine and the server is encrypted with SSH. You are
responsible for the server and for your choice of hosting provider.

Anthropic, Google and Telegram may process data outside the European Economic Area, for example in the United States. Their own
policies give the details.

## How long is the data kept?

- **On your machine:** tasks, letters, conversations and the audit log stay until you delete them. The program doesn't delete any of
  them by itself, except the letters Brigi sorts as news or ads.
- **In the relay:** the text of delivered messages is deleted after 7 days by default. The ID and time of sent messages are kept, so
  that nothing goes out twice.
- **Error log:** files for at most 30 days are kept.
- **At the outside services:** as set out in their own policies.

## How can you delete your data?

- **Disconnecting Gmail:** use the "Leválasztom a postafiókot" (Disconnect the mailbox) button in the settings ("Beállítások"). The
  program then deletes its access and asks Google to revoke it too. You can check this in your
  [Google Account](https://myaccount.google.com/connections). Letters that were already downloaded stay on your machine.
- **Deleting all local data:** stop the company with the "Leállítás" (Stop) button, then delete the data folder. On macOS, also delete
  the entries named `OwnCompany` from the Keychain.
- **Your own server:** stop the service, then delete its database (`/var/lib/owncompany-relay`) and its settings
  (`/etc/owncompany-relay.env`).
- **Outside services:** you can delete the data they hold in your own account or by asking them.

The program currently has no way to permanently delete a single letter or task.

## Artificial intelligence

Letters and tasks are processed by artificial intelligence, so the sorting, a summary or a deadline can be wrong. Check anything
important in the original letter. The program doesn't send mail, publish anything or make payments in your name.

## Rights

Where the GDPR applies, the people whose data is processed can ask for information, access, correction, deletion, restriction and data
portability, and can object to the processing. If your letters contain somebody else's data, they can turn to you with such a request.
For data held by an outside service, contact that service.

Complaints can be made to the data protection authority of your country. In Hungary this is the
[National Authority for Data Protection and Freedom of Information (NAIH)](https://www.naih.hu).

## Changes and contact

If the way the program handles data changes, this policy will be updated. Earlier versions can be found in the history of the repository.

For questions, the developer can be reached on [GitHub](https://github.com/ModernMube). Please don't put personal data in a public issue.
