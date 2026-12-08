# Console

Runs the Windows command prompt in a tab. Type in the console to work in it yourself; type in the AI bar to say what you want done, or to run a command from there. A WSL distro's own shell is the [WSL shell](help:WslShell).

---

## Running commands
- Each Console tab runs its own shell for as long as the tab is open, with its own folder, history and environment. Open as many as you need.
- What you type in the console goes to the shell, whatever it reads like. None of it is sent to the assistant when you press Enter.
- Arrow keys, Tab, Home, End, Page Up, Page Down and Ctrl-combinations go to the shell, so interactive programs work as they do in any terminal.
- Ctrl+C stops a command — unless something is picked out, when it copies that instead. When a command ignores it, Ctrl+Break force-stops that command and everything it started, and leaves the shell running.
- Ctrl+V, Shift+Insert or right-click Paste types the clipboard into the shell. A program that asks for it — bash, for one — receives a paste as pasted text, so no line of it runs on its own.
- Characters typed with an input method are composed at the cursor, as in any editor.
- Open a console on a folder or a whole drive with Cmd Here, in the folder's actions on the [File System](help:FileSystem) page. It starts in that folder. Cmd Here is offered on this computer's folders; a WSL distro's offer Shell Here, which opens the distro's own shell.

## The screen
- [The console](locate:Console_Terminal) shows what programs print in their own colours and styles, the sixteen standard colours drawn in your theme's, so they read on a light theme as on a dark one.
- Drag to pick text out; double-click picks a word, triple-click a line, Shift+click extends what is picked. Ctrl+Shift+C, or right-click Copy, copies it — or the whole session, scrollback included, when nothing is picked out. Right-click Select all picks out everything.
- Scroll back with the wheel, the scroll bar, Shift+Page Up and Page Down, or Ctrl+Shift+Up and Down. While you are at the bottom the console follows new output; scrolled back, it stays where you are until you type. In a full-screen program the wheel moves through it as its arrow keys do.
- Right-click Clear scrollback forgets what has scrolled away and keeps the screen.
- Ctrl+wheel, or the zoom chip beside Configure, makes the text larger or smaller; the shell is told how many columns and rows now fit.

## With the assistant
- Say what you want done in [the AI bar](locate:AiInputBox) — `what is filling this disk?`. The assistant answers in the AI bar, as on every page.
- The assistant reads what the commands it runs print, and can see what else is on the screen then, so a password or token shown there is seen too.
- While a program is running, what you type goes to that program, so a `y` or a password is never treated as a question or kept in history.
- The assistant knows the console's folder and that cmd.exe runs there, so it uses cmd's syntax.
- What the assistant may reach is the console's folder and everything under it. That folder is where the shell really is, asked of Windows, never read off the screen, so printing a file cannot move it.
- A shell started inside the console — PowerShell, or another cmd — keeps a folder of its own. The path bar, the Files tab and the assistant stay on the console's own cmd until you leave it.
- With your approval it can run commands in this console, read the output and carry on. Plain output reaches it as text; a full-screen program reaches it as its screen.
- A command the assistant ran that keeps going becomes one of its background tasks, which you can see and stop. When it finishes, or stops to wait for input, and you are still in the console, the assistant picks it up there; anywhere else, a notification tells you.
- Ask a follow-up while a command it started is still going and it knows what that command has printed so far.
- A process that will never return to a prompt, such as a web server, is reported as long-running. One waiting for input is answered, or you are asked.
- It can put a suggested command in the AI bar with a `>` in front, for you to edit and run.
- Type into the console or press Ctrl+C and the background task stops watching it.

## The AI bar
- A line that is clearly a command runs in the console, and no model sees it: `git status`, `./build.sh`, anything with flags such as `dir /s`.
- A line that is clearly a request goes to the assistant: `why did that fail`, `show me the largest files`.
- A line that could be either — `find large files`, `make install` — is put to your workspace's Disambiguation model, which may be an online one. It runs only if the model says it is a command; otherwise, or with no such model, the assistant has it.
- Start the line with `>` to run it in the console whatever it reads like, with no model seeing it — `>git status`. Use it for an unusual command holding a secret.
- A command from the bar or the assistant first clears anything half-typed at the prompt, so it runs exactly as written.
- With the bar empty or starting with `>`, Up and Down walk back through your commands, most recent first.
- Drop files onto the bar to insert their paths, quoted where they contain spaces. This works on every tab.

## Files and history
- [The Files tab](locate:Console_FilesTab) lists the console's current folder and follows the shell as it moves.
- Double-click a folder to change into it.
- Drag an entry onto the console to type its path, or onto the AI bar to use it there. [Show me](locate:Console_FilesTab,AiInputBox) Files dropped in from elsewhere work the same way.
- Every command you run is listed on the right, newest first. Click one to run it again; it moves back to the top instead of being listed twice.

## Environments
- An environment is a named shell set-up: a tab title, a command sent as soon as the first prompt appears, and variables applied as the shell starts.
- When you have more than one environment, Cmd Here asks which to use. Tick Always use this environment for this location and that folder stops asking.
- [The tab](locate:TabItem_Console) takes the environment's title.
- [The Configure button](locate:Console_Configure) opens this workspace's environments: add, rename or remove them, see which locations are pinned, and unpin them. Renaming an environment keeps its pinned locations.
- Environments and pins belong to the workspace, so separate workspaces keep separate shells.

## Environment variables
- [The Environment tab](locate:Console_EnvironmentTab,Console_EnvFilter,Console_AddEnvVar) lists the variables every shell you open inherits, sorted by name, with a filter that matches names and values.
- Right-click one to copy it as `NAME=value` or to edit it. Add a new one with ＋.
- Saving asks how far the change reaches: Session, this running shell only, gone when the tab closes; User, your Windows user environment, kept, with no elevation; or Machine, every account on the PC, which takes a Windows administrator prompt.

