# Using Claude Code with your Claude login

Claude Code is the terminal version of Claude. You can sign it in with your normal **Claude account** (the one you use on claude.ai or in the Claude desktop app) instead of an API key. Its usage then comes out of your plan.

## What you need

- A **paid Claude plan**: Pro, Max, Team or Enterprise. The free plan doesn't include Claude Code.
- An internet connection.
- **Windows only:** Git for Windows (https://git-scm.com/download/win), installed with the default options.

## 1. Install

**Windows (PowerShell):**

```powershell
irm https://claude.ai/install.ps1 | iex
```

**macOS / Linux / WSL:**

```bash
curl -fsSL https://claude.ai/install.sh | bash
```

Close the terminal and open a new one, then check the install:

```bash
claude --version
```

## 2. Sign in with your Claude account

```bash
claude
```

1. A browser window opens.
2. Choose **Claude account with subscription**.
3. Sign in with the same account you use on claude.ai or in the desktop app.
4. Back in the terminal you'll see that you're signed in. Type `/exit` to leave.

You only need to do this once per computer.

**Switch account or plan later:** run `claude`, then type `/login`.

## 3. Use it

**Interactive** (chat in the terminal, working in the current folder):

```bash
cd my-project
claude
```

**One-off question** (prints the answer and exits; good for scripts):

```bash
claude -p "Explain what this folder contains"
```

**Choose a model:**

```bash
claude -p "Summarise README.md" --model sonnet
```

Common names: `opus` (most capable), `sonnet` (balanced), `haiku` (fastest).

**Machine-readable output** for your own programs:

```bash
claude -p "Reply with a JSON list of three colours" --output-format json
```

It prints a JSON object; the answer is in its `"result"` field.

**Long prompts from a file or another program** (sent on standard input):

```bash
cat prompt.txt | claude -p --output-format json
```

**Let it look at images in a folder, read-only:**

```bash
claude -p "Describe the image photo.jpg in this folder" --add-dir ./images --allowedTools Read
```

`--allowedTools Read` lets Claude read files but not edit them or run commands.

## Calling it from your own app

Run `claude` as a child process:

1. Arguments: `-p --output-format json` (plus `--model …` if you want).
2. Write the prompt to the process's **standard input** (UTF-8) and close it.
3. Read **standard output** and parse the JSON. Use `result` as the answer; if `is_error` is `true`, show `result` as the error.
4. Some versions print an array of events: take the last item whose `type` is `"result"`.
5. Set a timeout. Large prompts can take a few minutes.

On Windows, if `claude` was installed with npm it's a `.cmd` file, so start it through `cmd.exe /c`.

## Troubleshooting

| Problem | Fix |
|---|---|
| `claude` is not recognised | Open a new terminal. If it's still missing, the default location is `%USERPROFILE%\.local\bin\claude.exe` (Windows) or `~/.local/bin/claude` (macOS/Linux); add it to your PATH |
| The browser shows an upgrade page | The account is on the free plan. Upgrade, then run `/login` |
| Signed in with the wrong account | Run `claude`, then `/login` |
| A usage-limit message | You've used your plan's allowance for now. Wait, or use a smaller model |
| The sign-in expired | Run `claude` and sign in again |

## Good to know

- Usage is shared with your normal Claude chats on the same plan.
- Claude Code works in the folder you start it in. Use `--allowedTools Read` when it should only read.
- Never share your sign-in. Each person signs in with their own Claude account.
