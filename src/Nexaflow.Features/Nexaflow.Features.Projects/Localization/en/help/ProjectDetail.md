# Project

Shows what has been happening in one project, and its description, completion criteria and backlog, which you change here.

---

## The six tabs
- Overview shows what has changed and what needs you. Project Details holds the name, description and completion criteria. Backlog holds the items. [Show me](locate:Projects_Tab_Overview,Projects_Tab_Details,Projects_Tab_Backlog)
- Plans holds what you mean to do and Memory what the project knows, both written by you and the assistant. [Show me](locate:Projects_Tab_Plans,Projects_Tab_Memory)
- Tasks holds work the assistant does by itself. [Show me](locate:Projects_Tab_Tasks)
- The page opens on Overview, or on Project Details while the project has nothing in it yet.
- The page follows the project's files. What the assistant or another window changes appears here, and anything you have typed and not saved is kept.
- The Projects breadcrumb goes back to the [project list](help:Projects).

## Overview
- The left side lists the project's changes, newest first: what changed, when, and whether you or the assistant did it. A dot and bold text mark what the assistant has done since you were last here.
- Waiting for you lists the tasks that have asked you something, or have ended and not been looked over. Click one to go to it. [Show me](locate:Projects_Overview_OpenTask)
- In progress lists the items that have been started and not finished. Waiting on lists the open items held up by somebody or something. Click an item to see it in the backlog. [Show me](locate:Projects_Overview_OpenItem)
- Conversations lists those started from this project with Task to AI or Plan with AI, with the summary and decisions noted when they ended. Click one to open it. [Show me](locate:Projects_Overview_OpenConversation)
- Decisions noted in those conversations are suggested for the project's memory. Keep makes one a note; Dismiss drops it. Neither is suggested again. [Show me](locate:Projects_Overview_KeepSuggestion,Projects_Overview_DismissSuggestion)
- An item counts as finished at the last status in the order set in Options, or when it is cancelled.

## Where it is kept
- A project is kept in a `.nf` folder inside its own folder: `project.json` for the name, description and criteria, a markdown file for each backlog item under `items`, each plan under `plans`, each note under `memory`, each task under `tasks` and each run of one under `runs`, and `activity.jsonl` for its history.
- Git passes the `.nf` folder over, because the folder holds a `.gitignore` saying so. Delete that `.gitignore` to keep the project's record in the repository; it is not put back.
- A file that cannot be read, because it is damaged or another program holds it, is never written over. The page says which and why and is read-only; repair the file, then open the project again.
- A project in the single `.project` file of an earlier version opens read-only, and you are asked whether to upgrade it. Answering later is the Upgrade button on the banner. Upgrading moves the project into a `.nf` folder, which keeps the original file.

## Project details
- The name and the description are saved as you change them. There is no save button for either.
- The description is markdown. Click a paragraph to edit it in place; the rest stays rendered.
- A solution file is shown when the project names one. It is not editable here.
- Modified, at the top right, is the time anything in the project last changed.

## Completion criteria
- A criterion is a sentence saying what has to be true for the project to be finished.
- Add adds an empty one; the ✕ beside a criterion removes it. [Show me](locate:Projects_Detail_AddCriterion)
- Each carries one of four states: should, shouldn't, done, faulted. Pick it from the dropdown beside the text.
- Criteria are saved as you add, change and remove them.

## The backlog
- Add an item by typing its title and pressing Enter, or by clicking + Add. [Show me](locate:Projects_Detail_NewTodoTitle,Projects_Detail_AddTodo)
- Select an item to edit it on the right. Its title, what it waits on and its description are saved only when you click Save or press Ctrl+S; until then its row carries a dot, and Save is offered only while there is something to save. Its status and who it is for are saved as soon as you change them. [Show me](locate:Projects_Detail_SaveItem,Projects_Detail_DeleteTodo)
- An item is for you, for the assistant, or for nobody yet. Giving it to the assistant is a note; Task to AI is what starts the work. [Show me](locate:Projects_Detail_Assignee)
- Waiting on is a note in your own words: a person, a decision, a delivery. Clear it when nothing holds the item up. [Show me](locate:Projects_Detail_WaitingOn)
- Under the title are the times the item was added, last changed and finished. An item from before these were kept has none until it changes.
- Drag an item up or down the list to change the order the work is taken in. The order is saved with the project. While a `?` search narrows the list, items cannot be dragged.
- Progress moves the item to the next status in the order set in Options, and is unavailable on the last one. The dropdown sets any status directly, including the cancelled one, which Progress steps past. [Show me](locate:Projects_Detail_StatusCombo,Projects_Detail_Progress)
- A cancelled item stays in the list, struck through.
- If a status has been deleted from Options, items on it are marked invalid and keep the old name until you pick a new status. They are never moved for you.
- Delete asks you to confirm, and cannot be undone.
- Type `?` and a word in the AI bar to narrow the list to items whose title or detail match.

## Plans
- + Plan begins a plan. A step is a line that starts with `- [ ]` and is not indented; lines indented beneath it are its detail. [Show me](locate:Projects_Plans_New,Projects_Plans_Title)
- A plan is a draft until you click Agree, which adds each step to the end of the backlog as an item. Agree is offered once the plan is saved. [Show me](locate:Projects_Plans_Save,Projects_Plans_Agree)
- After that the plan says Agreed, In progress or Done by where its items stand, and lists them under its text. Click one to see it in the backlog. [Show me](locate:Projects_Plans_OpenItem)
- Changing an agreed plan's text does not change its items. Deleting a plan leaves them too.

## Memory
- Notes are kept in six groups: rules, decisions, background, people, open questions and your preferences. A topic is a heading of your own within a group. [Show me](locate:Projects_Memory_Filter,Projects_Memory_Group,Projects_Memory_Topic)
- Rules and preferences are what the assistant keeps to. Rules hold for this project; preferences hold for every project of the workspace, are kept on this computer rather than with the project, and are not in its history.
- + Note begins a note, and Save keeps it. [Show me](locate:Projects_Memory_New,Projects_Memory_Save)
- Linked to lists the backlog items, plans, conversations, notes and files a note is about. Click one to go to it. [Show me](locate:Projects_Memory_OpenRelated)
- A note that another has taken the place of stays, struck through, and is no longer followed. Deleting the newer one brings it back.

## Tasks
- A task is work the assistant does by itself. Begin one with + Task, or with Make a task on a backlog item, say what to do, and save it. [Show me](locate:Projects_Tasks_New,Projects_Detail_MakeTask)
- Tick what it may do without asking: change the backlog, write draft plans, create and change files. Files are changed where they are in the project's folder, and there is no undo, so keep the folder in Git or a backup if that matters. [Show me](locate:Projects_Tasks_MayBacklog,Projects_Tasks_MayPlans,Projects_Tasks_MayFiles)
- Anything else that would ask you, such as deleting a file or setting a rule, waits for your answer. Allow it once, allow it for this run, or don't allow it; the task carries on either way. [Show me](locate:Projects_Tasks_Allow,Projects_Tasks_AllowAlways,Projects_Tasks_Refuse)
- It stops when it has used its minutes or its steps. Time spent waiting for you does not count. [Show me](locate:Projects_Tasks_Minutes,Projects_Tasks_Steps)
- Start runs it, with the model the workspace uses for General Intelligence. If that model is in the cloud, what the task reads is sent there. One task runs in a project at a time. [Show me](locate:Projects_Tasks_Start)
- You can close the project while it runs. The window shows the task at the top left, where you can go back to it or stop it. If you close Nexaflow, the run ends and is marked Interrupted.
- Each run keeps its report, what it did call by call, and the project's files that changed while it ran, including any you changed yourself. Mark as reviewed takes it off the Overview. [Show me](locate:Projects_Tasks_Runs,Projects_Tasks_Reviewed)

## With the assistant
- It can read this project in full — description, completion criteria, every backlog item, its plans and memory, the history, and what its conversations came to.
- It can read one backlog item, named by title or id, or the one you have selected.
- Task to AI opens a conversation asking it to carry the selected item out; Plan with AI asks it to plan the work first. Both attach the project and its folder as context, and both name the item's title, status and detail.
- It can change what you can change here: the name and description, the criteria, and the backlog's items. It asks you before each change, and the history says the assistant made it.
- It adds decisions, background, people and open questions to the memory without asking. It asks before setting a rule or a preference, and before saving a plan or a task. Only you can agree a plan or start a task.
- It can show you an item, or open one of the project's conversations, without asking.
