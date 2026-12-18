# Web browser

Opens web pages and local HTML files in a tab.

---

## Opening a page

- Open an HTML file: choose **Browse** on any `.html` or `.htm` file in the File System page.
- Open the address a shortcut points to: open the `.url` file.
- An address handed over by another page, such as a device's published address on the Network page, opens here.
- Type a web address on its own in [the AI bar](locate:AiInputBox), starting with `https://` or `http://`, and it opens here instead of going to the assistant. An address inside a sentence is still a question for the assistant.
- Type `/web` in the AI bar to open the workspace's home page. It is Google until you set another as **Home page** under **Web** in the workspace's Configure page.
- A page inside an archive or a disk image is unpacked to a temporary copy first, then shown.

## Moving around

Getting about is done from [the toolbar above the page](locate:Web_Back,Web_Address,Web_Reload).

- Click links in the page and they load in this tab.
- Step through the pages you have visited with [Back and Forward](locate:Web_Back,Web_Forward). Each is greyed out until there is somewhere to go.
- Fetch the current page again: [Reload](locate:Web_Reload).
- A link that opens a new window, or a page opening one, opens it as a new Web tab beside this one. The page that opened it can still reach it, so a sign-in window works as it does in any browser, and it closes its tab when it is done.
- Jump to a point of the site: click that part of [the breadcrumb bar](locate:Chrome_BreadcrumbBar), which splits the address into the site and each part of its path.
- The tab is titled with the page's own title, or the last part of the address, or the file name for a local file.

## The address bar

[The address bar](locate:Web_Address) shows the page's address. Click it, or press **Ctrl+L**, **Alt+D** or **F6** — in the page too — to type over it.

- Type an address and press **Enter** to go there. You can leave off `https://`: `bbc.co.uk` or `example.com/news` goes to the site, and `localhost:5000` or an IP address goes there over `http://`. A path on this PC opens that file.
- Type anything else and press **Enter** to search for it. Start with `?` to search for something that looks like an address. Searches use Google until you set another **Search address** under **Web** in the workspace's Configure page, with `%s` where the words go.
- As you type, [the list under the bar](locate:Web_Suggestions) shows where **Enter** goes, then the pages you have visited that match. **Up** and **Down** choose one, **Enter** goes to it, and **Escape** puts the page's address back.
- Take a page out of your history with [the cross beside it](locate:Web_SuggestionRemove), or by choosing it and pressing **Shift+Delete**. [Clear browsing history](locate:Web_ClearHistory) empties it.
- Each workspace keeps its own history on this PC for 90 days. To keep none, turn off **Remember the pages you visit** under **Web** in its Configure page.

## Your default browser

- Open the address this tab started from in Windows: [Open in your default browser](locate:Web_OpenExternal).
- Only web and file addresses are handed to Windows; anything else is refused with a message.
- If the browser cannot start in this tab, the page area says why and offers the same button, plus a link to install the Microsoft Edge WebView2 runtime when that is what is missing. You are also prompted at once to open the page in your default browser instead.

## The assistant

- It sees a screenshot of the page, not its text or its source.
- It can scroll about three quarters of a screen at a time, down or up.
- It cannot click, type or navigate.
- It knows the address and title of the page, and whether it is still loading.

## Elsewhere in the app

- Pin a site to the ribbon: drag a link out of another browser and drop it on the ribbon. It becomes a button that opens that address here.
- Cookies and sign-ins are kept for your Windows account between sessions.
- Tear the tab into another window and the page keeps its place and its history.
- The page steps aside while an assistant answer or Options covers it, and comes back after.
- Closing the tab shuts its browser down.
