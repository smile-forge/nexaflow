# WSL shell

Runs a WSL distro's own shell in a tab — bash, zsh or whichever shell your Linux account logs in with — in a folder of the distro, and is your way between Windows and Linux: files move both ways, folders stay in sync, long commands tell you when they end, and what you type is completed as you go. The Windows command prompt is the [Console](help:Console).

---

## Opening a shell
- On the [File System](help:FileSystem) page, open a distro from This PC, go to a folder and choose Shell Here in its actions. The shell starts in that folder; on the distro's row in This PC it starts at the distro's root.
- The tab is named after the distro, which [the path bar](locate:Wsl_Distro,Wsl_Path) shows with the folder as Linux names it, such as `/home/adam`. With bash or zsh it follows the shell as it moves. [Browse](locate:Wsl_OpenInBrowser) opens that folder in the file browser.
- What you type in the terminal goes to the shell. Arrow keys, Tab, Ctrl-combinations and full-screen programs' keys go to it as in any terminal. Ctrl+V pastes; a path of this PC pasted on its own — as Explorer's address bar or Copy as path gives it — arrives as Linux reaches it, such as `/mnt/c/Users/adam/My Site`.

## Suggestions as you type
- When you pause while typing at the prompt, [a list under the cursor](locate:Wsl_Completions) offers what could come next: commands you ran before, the distro's own completion for the word — programs, options, subcommands, git branches, files — and the folders of this PC open in your other tabs, by the path Linux reaches them at.
- Up and Down choose, Tab takes the choice, Esc puts the list away. Enter runs the line as typed. With no list up, every key is the shell's, Tab included.

## Files between Windows and Linux
- [The Files tab](locate:Wsl_FilesTab) lists the shell's folder on the same list the file browser shows folders on, files first, with its files named as Linux names them — `at 12:30.txt` too. It follows the shell as it moves.
- Drop files from Windows on the list to copy them into the folder, [paste](locate:Wsl_PasteFiles) files you copied in Explorer, or pick them [from Windows](locate:Wsl_CopyFromWindows). Each copy carries on in the background — listed with the AI bar's tasks — keeps Linux's permissions, and tells you when it is done.
- Double-click a folder to change into it, or a file to open it in Nexaflow. Right-click a file to [open it, copy it for Explorer to paste, or copy it to a folder of Windows](locate:Wsl_FileOpen,Wsl_FileCopy,Wsl_FileCopyToWindows). Drag an entry onto the terminal to type its Linux path, or out to another program.
- While a shell is open, the file browser offers **Copy to** *your distro* on this PC's files and folders: they go into the folder of the shell you looked at last.

## Folders kept in sync
- [The Sync tab](locate:Wsl_SyncTab) keeps a folder of this PC and a folder of the distro the same, one way: [Sync a folder…](locate:Wsl_AddSync) asks for the two folders, which way to copy, what to copy — patterns such as `*.cs; src/**`, everything when empty — what never to copy, and whether what is deleted at the source is deleted too. `.git`, `node_modules`, `bin` and `obj` are left out to start with.
- The folders are compared first, then every change at the source is copied once it settles. Each sync says where it stands, and can be [paused, resumed, edited or removed](locate:Wsl_SyncPause,Wsl_SyncResume,Wsl_SyncEdit,Wsl_SyncRemove). Removing one deletes nothing it copied.
- Folders are kept in sync while a shell of that distro is open, however many are: closing the last one stops them.

## Long commands
- Leave a command running and look at another tab: the window's status area holds [a small remote for it](locate:Wsl_Remote) — what runs and for how long — with a way to interrupt it and a way back. It also shows while folders are kept in sync.
- When a command that ran for more than ten seconds ends while you are elsewhere, you are told how it ended, with its exit code, and the notice brings you back to the shell.
- Ctrl+Enter in the AI bar runs the line in the background, with no terminal: the shell stays free and you are told when it ends. A History entry's menu does the same. [Background runs](locate:Wsl_Runs) are listed beside the terminal; open one to read what it printed, copy it, or stop it.

## Variables
- [The Environment tab](locate:Wsl_EnvironmentTab) lists the distro's variables, never Windows'. [Live and Startup](locate:Wsl_EnvLive,Wsl_EnvStartup) switch between the variables this shell holds now, updated at each prompt, and the ones a new shell starts with once its startup files have run.
- Right-click a variable to copy or edit it, or add one with ＋. Saving asks how far it reaches: Live, an `export` in this shell; or Startup, a line kept in your startup file so every new shell has it. That file is the one your login shell reads — `.bash_profile`, `.bash_login` or `.profile` for bash, `.zshenv` for zsh — and Nexaflow's lines go between its own marks at the end, leaving yours as they are.
- Live is listed only for bash and zsh, whose prompts report it; another shell lists what a new one starts with.

## History
- [History](locate:Wsl_History) lists the commands run here, newest first. Click one to run it again, or right-click it to run it in the background.

## The AI bar and the assistant
- A line that is clearly a command runs in the shell, and no model sees it; a request goes to the assistant; one that could be either is put to your workspace's Disambiguation model. Start a line with `>` to run it whatever it reads like.
- Files dropped onto the bar are given as their Linux paths.
- With your approval the assistant can run commands in this shell, read the output and carry on, using the distro's own syntax. It may reach the shell's folder and everything under it — where Linux says the shell is, never what the screen shows.
