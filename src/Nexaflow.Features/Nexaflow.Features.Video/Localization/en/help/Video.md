# Video player

Plays a video file in a tab.

---

## Opening a video

- Choose **Play Video** on a video file in the File System page. Common video extensions also open here on a double-click.
- The tab opens with a *Loading…* placeholder while the file is read in the background.
- A file inside an archive or a disk image is extracted once to a temporary copy, and that copy is reused for everything else.
- Nothing plays until you press the large play button on the still that covers the picture. [Show me](locate:Video_BigPlay)
- If the file will not open, the reason is shown on the picture. An engine failure it cannot recover from closes the tab with a notification.
- Options → Video has one setting: hardware-accelerated decoding, off by default. Turn it on for smoother playback of very large video; it applies to videos you open from then on.

## Playback controls

- Play and pause. Clicking anywhere on the picture does the same. [Show me](locate:Video_PlayPause)
- Skip back or forward five seconds at a time. [Show me](locate:Video_StepBack,Video_StepForward)
- Scrub with the timeline. Elapsed time is on its left, total on its right. [Show me](locate:Video_SeekBar)
- Mute [Show me](locate:Video_Mute), or set the level on a 0–100 volume slider — the mouse wheel over it steps it too [Show me](locate:Video_Volume). The two are separate.
- Choose 1×, 1.25×, 1.5× or 2× speed. The button shows the rate you are on. [Show me](locate:Video_Speed)
- Switching to another tab pauses the video. Press play again when you come back.

## Keys

The same keys work in the tab and in fullscreen:

| Key | Does |
|---|---|
| Space or K | Play or pause |
| ← / → | Back or forward five seconds |
| ↑ / ↓ | Volume up or down |
| M | Mute or unmute |
| F | Fullscreen, or back to the tab |
| I | Show or hide the info panel |
| Esc | Leave fullscreen |

## Subtitles and scenes

- If the file carries text tracks, a **CC** button appears on the bar. It lists every subtitle track the file declares — named from the track's own name, description or language — plus **Off**. A file with no text tracks does not show the button. [Show me](locate:Video_Subtitles)
- The scene strip is 32 thumbnails sampled evenly across the clip, each stamped with the time it came from. Click one to jump there. Click one before you have started the video and it starts and lands on that point once the first frame is up. [Show me](locate:Video_SceneStripToggle)
- The scene you are watching is framed in the accent colour, and the strip scrolls to keep it in view as the video plays.
- Sampling runs on a second, short-lived decoder, so building the strip does not disturb what you are watching. The first thumbnail is the still you see before pressing play.

## File details

- Open the info panel to see what the player read out of the media. Rows appear only when the file reports them, and their values can be selected and copied. [Show me](locate:Video_InfoToggle)
- File: name, container, size on disk and duration.
- Video: codec, resolution, frame rate and bitrate.
- Audio: codec, channel layout, sample rate and language.
- Subtitles: one entry per text track, with its language.

## Cutting something out of a frame

- Pause on the frame you want and press the scissors. The frame opens at the video's own size in the image editor's Cut out, where you click the thing to keep — or name it — and copy or save it without its background. The frame opens as a draft: **Save as** keeps it, and until then it is kept only until Windows clears its temporary files. [Show me](locate:Video_CutOutFrame)
- A clip the assistant makes with nowhere asked to save it opens here as a draft, with a strip over it saying it is not saved yet: **Save as** keeps it where you choose, and the tab becomes that file.

## Fullscreen

- Fill the whole display with the video, with the same transport bar driving the same playback. Double-clicking the picture does the same. [Show me](locate:Video_Fullscreen)
- While the video plays and the mouse rests, the bar fades and the pointer hides; move the mouse to bring them back.
- Esc, a double-click or the same button returns you to the tab.

## The assistant

- It knows which video is open, what the media is, and where the playhead is.
- Ask what is on screen and it captures the frame you are on and receives it as an image. The frame goes into the conversation and is not written to disk.
- Ask for the media details: container, duration, position, state, speed, volume and, once the file is read, the codec, resolution and track rows from the info panel.
- Ask it to move the playhead to a timestamp. That asks your approval first, because it changes what you are watching.
- Two video tabs pinned into one conversation stay separate, so it does not confuse one clip's tools for another's.
