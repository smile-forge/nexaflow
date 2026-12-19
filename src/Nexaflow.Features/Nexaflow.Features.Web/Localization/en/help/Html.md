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

- Click links in the page and they load in this tab. **Ctrl+click** a link to open it in a new tab behind this one, which stays in front; **Ctrl+Shift+click** opens it in front.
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
- Pin the page to the ribbon with [the star](locate:Web_Pin) at the end of the bar. It becomes a button that opens the page in a Web tab.

## Is the connection safe?

[The icon at the start of the address bar](locate:Web_Security) says how the page came. Click it for the details.

- A padlock: the site is over `https://` with a certificate the browser trusts. The details show who the certificate was issued to, who issued it, until when it holds, and the protocol.
- A warning sign: **Not secure**. The page, or part of it, came without encryption, or you went past a certificate that failed. Don't enter passwords or card details there.
- A circled *i*: a file on this PC, which crossed no network.

When a site's certificate fails (it has expired, it is for another site, it was withdrawn, or nobody the browser trusts issued it), [a panel](locate:Web_CertificateHeading) stands in for the page and says why.

- [Go back](locate:Web_CertificateBack) returns to the page you came from.
- [Continue to the site anyway (unsafe)](locate:Web_CertificateContinue) goes on to it. The browser lets that site past until Nexaflow restarts, and the icon stays at **Not secure**. Do this only for a site you trust, such as a router or a test server on your own network.

If the page stops working, or the browser ends, [a panel](locate:Web_CrashedHeading) says so. [Reload](locate:Web_CrashedReload) loads it again, starting the browser again if it has to.

## Find, zoom and print

- [Find](locate:Web_Find), or **Ctrl+F**, opens [the find bar](locate:Web_FindText) under the toolbar. What you type is found as you type it and every match is highlighted; the bar says which of how many is chosen.
  - **Enter**, **F3** or [the down arrow](locate:Web_FindNext) goes to the next match; **Shift+Enter**, **Shift+F3** or [the up arrow](locate:Web_FindPrevious) to the one before.
  - [Match case](locate:Web_FindMatchCase) finds only the same capitals.
  - **Escape** or [the cross](locate:Web_FindClose) closes the bar and takes the highlights away.
- [The zoom chip](locate:Web_ZoomLabel) sets how large the page is drawn. **Ctrl+plus**, **Ctrl+minus**, **Ctrl+0** and **Ctrl+mouse wheel** in the page do the same. A site keeps the zoom you last gave it, on every page of it and next time too.
- [Print](locate:Web_Print), or **Ctrl+P**, opens the print preview, where you can also save the page as a PDF.

## Sound and full screen

- A page opens with its sound muted. [The speaker](locate:Web_Sound) lets it be heard, but only while its tab is the one in front: switch to another tab and it goes quiet, and it is heard again when you come back. Press the speaker again to mute the page.
- A tab playing sound shows a speaker after its title, crossed out while the sound is muted.
- While a page loads, its tab shows a turning arc in place of its icon; once loaded, a web site's tab shows the site's own icon.
- A video's full-screen button fills the whole display with it. Press **Escape**, or the page's own button, to bring it back to its tab.

## Downloads

- A file you download goes straight to your Downloads folder. If a file of that name is there already, the new one is numbered: `report (1).pdf`.
- To use another folder, set **Download folder** under **Web** in the workspace's Configure page. To be asked where each one goes, turn on **Ask where to save each download**.
- [Downloads](locate:Web_Downloads), or **Ctrl+J**, lists the workspace's downloads, latest first, with how far each has got. It appears once there is one.
  - [Open](locate:Web_DownloadOpen) a file that has come, or [show it in its folder](locate:Web_DownloadFolder).
  - [Cancel](locate:Web_DownloadCancel) one still coming in.
  - [Clear finished](locate:Web_DownloadsClear) takes the ones that have ended off the list. Their files stay.
- A notification says when each download has come, or failed.

## Keys

The app's keys work while the page has the focus, as they do anywhere else: **Ctrl+T** opens a new Web tab, **Ctrl+W** closes this one, **Ctrl+Shift+T** reopens the tab closed last, and **Ctrl+PageDown**, **Ctrl+PageUp** and **Ctrl+Tab** do what they always do. Copy, cut, paste, undo, redo and select all stay the page's.

## Passwords

When you sign in to a site, the browser offers to save the password, and fills it in the next time. Saved passwords stay on this PC, for your Windows account. To have none saved, turn off **Offer to save passwords, and fill them in** under **Web** in the workspace's Configure page. Passwords saved in Edge or Chrome are not shared with Nexaflow.

## Nexaflow as your default browser

Nexaflow is listed among the web browsers Windows knows of. To have links you click in other apps (mail, chat, documents) open in Nexaflow, choose it in Windows: **Settings › Apps › Default apps › Nexaflow › Set default**. Windows lets only you make that choice. A link then opens as a Web tab in the Nexaflow window that is open, or in a new window when none is; an `.html` file opened from Explorer does the same.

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

- Pin a site to the ribbon: drag a link out of another browser and drop it on the ribbon, or click the star in the address bar. It becomes a button that opens that address here.
- Cookies and sign-ins are kept for your Windows account between sessions.
- Tear the tab into another window and the page keeps its place and its history.
- The page steps aside while an assistant answer or Options covers it, and comes back after.
- Closing the tab shuts its browser down.
