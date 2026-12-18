# Images: How a Picture Was Made, Variations, History and Generation Settings — Specification

## 1. Purpose

Making a picture in Nexaflow is a single shot. You set it up, draw one picture, and the settings are gone. To try again
you set everything up a second time and hope the seed you didn't see was a good one. Iterating is the everyday loop in
InvokeAI: draw several, compare, keep the best, then reuse what worked. This change brings that loop to every model
the workspace draws with, the cloud models included, without adding a model.

It does four things:

1. **Every picture remembers how it was made.** The prompt, model, seed, size, steps, guidance, LoRA and, for an edit,
   its sources are written into the picture, onto its layer and into the workspace's history.
2. **Recall and More like this.** One click puts a picture's settings back into the form that made it. Another click
   draws new pictures from the same settings with new seeds.
3. **Variations.** One request draws two to four pictures. They arrive side by side, you keep the one you want, and
   the rest are let go.
4. **Generation settings.** Steps, guidance and LoRA strength can be set, inside safe ranges that each model's
   catalog entry gives.

## 2. Principles

- **What is recorded is what was used.** The record holds the seed the model actually drew from, and the steps and
  guidance it actually ran with, not what the form showed. A seed left empty is chosen by the provider and reported
  back.
- **One record, three homes.** A picture's file, its layer and the history all hold the same record, written the same
  way (an XMP packet). Whatever is read back from one reads back from the others.
- **The model decides what is offered.** Steps, guidance, variation count and LoRA strength are offered only where
  the model takes them, within the ranges its catalog gives. This is how aspects, details and LoRAs are offered today.
- **Nothing lands in a folder unasked.** A single picture is saved where it was asked for, as it is today.
  Variations are drawn as drafts, and only the ones kept are saved or laid on the canvas.
- **The person and the assistant get different tools.** A person chooses from a strip of variations. The assistant
  asks for variations and leaves the choice to the person, and it reads the history as compact text, not pictures.

## 3. What is there today

| Area | Today | Gap |
|---|---|---|
| Gen Image (`GenerateImageOptions`) | Prompt, quality row, aspect, resolution, detail, seed, negative prompt, transparency, LoRA | No steps, guidance or LoRA strength. One picture per request. Settings reset every time. |
| Seed | `PictureAsked.Seed` is an `int?`. An empty seed becomes `Random.Shared.NextInt64()` in `OwnedImageGenerationProvider` and is never reported. | The seed used is lost, and a 64-bit seed doesn't fit the `int` the form and tools take. |
| Host (`Draw`, `HostedSampler`) | `Steps`, `Shift` and `Guidance` are fixed per model in `HostCatalog`. `Draw` carries one seed and a LoRA strength. | No steps or guidance per request. One picture per request, so a batch encodes the prompt again for every picture. |
| Provider contract (`IImageGenerationProvider`) | `GenerateImageAsync` returns one `GeneratedMedia(Media, Note)`. | Nothing reports what was used, and there's no way to ask for several pictures. |
| Saved file (`GeneratedFiles.KeepAsync`) | Saves the provider's bytes as they arrive. | No metadata. |
| Metadata (`Features.Images/Editing/Metadata`) | XMP is read and written for PNG, JPEG, WebP and TIFF (`PngMetadata`, `JpegMetadata`, `WebpMetadata`, `XmpLocator`), and carried through saves (`MetadataBlocks.ForSavedPicture`). | It lives in the Images feature, so the Assistant, which saves generated files, can't reach it. |
| Layers (`Layer`, `CanvasPictures`, `PendingPicture`) | A generated or edited picture arrives as a `PictureLayer` above the active layer. | The layer doesn't know how it was made, and there's one picture per job with no choosing. |
| OpenRaster (`OpenRasterPackage`) | Nexaflow's own data is kept under its namespace. | Nowhere to keep a layer's record. |
| History | None. `images-edit-ai-history` is undo and redo. | No record of what was made. |

## 4. The record: `MadeWith`

`MadeWith` is a contract record in `Features.Common`, beside `PictureAsked`, so the Assistant, the Images feature and the
history's contract (§7.1) share it. It maps itself to and from plain XMP properties; the bytes of the packet are
`Nexaflow.Media`'s (§4.2). It holds:

| Field | Meaning |
|---|---|
| `Kind` | `Drawn` (from a prompt), `Edited` (`edit_image`), `Filled`, `Expanded`, `Changed` (the Artist's AI edits), or `Layer` (a canvas's Generate layer). |
| `Prompt`, `NegativePrompt` | As sent: the instruction, for an edit. |
| `Model` | The provider's name, the model id and its display name when made, and whether it was the high-quality row. |
| `Aspect`, `Resolution`, `Detail`, `Width`, `Height` | What was asked for, and the size actually drawn. |
| `Seed` | The seed drawn from, a whole number of 0 or more. Null only for a model that takes no seed. |
| `Steps`, `Guidance` | The values the sampler ran with, and whether each was the model's own. Null for a model that doesn't report them (the cloud models). |
| `Lora`, `LoraStrength` | The LoRA id and the strength it was drawn at. |
| `TransparentBackground` | As asked. |
| `Sources` | For an edit: the SHA-256 of each source picture (via `PictureDataHash`), whether a mask was sent, and the area of the canvas it covered. Never the pixels. |
| `Batch`, `Index`, `Count` | The variation's batch id, its position and the batch size. Siblings share the batch id. |
| `Made`, `App` | When it was made (UTC), and the app version. |

The record is versioned. A reader keeps the fields it doesn't know, so a newer record survives a round trip through
an older app.

### 4.1 Reported back from the provider

`GeneratedMedia` gains `Used`, of type `ImageUsed(int? Seed, int? Steps, double? Guidance, double? LoraStrength, int?
Width, int? Height)`, set by the provider:

- `OwnedImageGenerationProvider` chooses an empty seed as `Random.Shared.Next()`, a non-negative `int`, so every seed
  it reports can be typed back into the form. It reports the steps and guidance it sent, or the catalog's.
- Cloud providers report nothing of their own. Wherever a provider gives no size, the record's is read from the picture's
  header (`PictureMeasure`).

`GenerateImageTool` and `EditImageTool` build the `MadeWith` from the request and `Used`. Every picture passes through
those two tools, whether a person, the Artist or the assistant asked for it, so one place records them all. A canvas
says which kind of making it was through `PictureAsked.MadeAs`, and `PictureEditAsked.MadeAs` and `Area`.

### 4.2 In the file: XMP

`MadeWith` is written as an XMP packet in its own namespace (`nexaflow-made`, prefix `nfm`). It uses plain RDF
properties, with one property per field and `nfm:Sources` as a sequence. A packet that is already there is merged,
not replaced.

The container writers move out of the Images feature into `Nexaflow.Media/Pictures/Metadata` (`PngMetadata`,
`JpegMetadata`, `WebpMetadata`, `MetadataBlocks`), with `PictureDataHash`, which hashes an edit's sources, because they
are byte-level and toolkit-free. The Images feature keeps using them from there. `PictureKeeping` writes the packet
into PNG, JPEG and WebP before `GeneratedFiles.KeepAsync` saves the file. A format with no XMP writer is saved as it is, and its record lives in the history alone.

`PictureDataHash` hashes image data only, so the packet doesn't change a picture's identity for its `.nfedit` sidecar.
Saving an edit keeps the packet, because `MetadataBlocks.ForSavedPicture` already carries XMP through saves.

### 4.3 On a layer

`Layer` gains `Made: MadeWith?`. It is set when `CanvasPictures` lays a generated or edited picture, and the first
layer of a file opened from a picture with a packet gets it too. It travels with the layer through copies,
duplicates and undo, because the layer is an immutable record.

OpenRaster writes it as a `data/nexaflow/made-<layer-id>.xmp` entry, named by `nexaflow:made` on the layer, the same way
`nexaflow:recipe` and `nexaflow:markup` point at their entries. Other readers ignore it. PSD doesn't carry it (§13).

### 4.4 In the history

See §7.

## 5. Recall and More like this

**Recall** puts a record's settings back into the form that makes that kind of picture:

- A `Drawn` record goes to Gen Image: the Images start screen's, in a new Images tab while a picture is open.
- A `Layer` record goes to the canvas's Generate layer panel.
- A `Filled`, `Expanded` or `Changed` record goes to that AI edit's panel on the open canvas, with the same prompt,
  seed and settings. The selection is the person's current one.

When the model that made the picture is no longer the workspace's, Recall fills in what the current model offers. A
note under the form names what was dropped, for example: "Made with HiDream-O1. This workspace draws with Z-Image
Turbo, so the same seed draws a different picture." A LoRA marked adult is dropped while Enhanced AI Protection Mode is
on, as it is when the picture is set up by hand.

**More like this** is Recall followed by drawing a batch of variations with new seeds (§6). It is the one-click way to
explore around a picture you like.

Both are offered in three places:

- **The open picture.** A "Made with" button on the Images toolbar is enabled when the picture has a record. It opens
  a flyout listing the record in plain words, with Recall, More like this and Copy prompt.
- **A layer.** The Layers panel's context menu offers Made with…, Recall and More like this. More like this draws the
  batch into the variations strip (§6.3), above that layer.
- **A history entry** (§7).

## 6. Variations

### 6.1 Contract

| Where | Addition |
|---|---|
| `ImageSettings` | `MaxPictures` (default 1): how many pictures one request can draw. |
| `PictureChoices` | `MaxPictures`, carried from the settings. |
| `PictureAsked`, `PictureEditAsked` | `Count` (default 1). |
| `IImageGenerationProvider` | `GenerateImagesAsync(ImageGenerationRequest, int count, CancellationToken) : IAsyncEnumerable<GeneratedMedia>`. The default implementation calls `GenerateImageAsync` `count` times, with seeds `s, s+1, …` for a model that takes seeds. |
| `PictureJob` | `Count`, plus `Pictures`: one task per picture asked for, in order, each completing with the path it was saved as as soon as it is, or with null where it was stopped, refused by the picture check, or could not be drawn. `Made` completes when the last has landed, with the first path made. |

Seeds go `s, s+1, … s+n−1`, where `s` is the seed given or a chosen one. Each picture's record holds its own seed, so
each can be reproduced alone.

Providers that can draw several pictures in one call override the default:

- **Owned models.** `Draw` gains `Count`. The host reads the prompt once and sets the LoRA once, then runs `Count`
  denoising passes. Each pass is decoded and sent back as its own `Drawn` reply (which gains `Seed`) as soon as it is
  done. Each pass still takes its turns on the GPU lane at the request's priority, so a batch doesn't hold up other
  work, and only one picture is decoded at a time, so memory stays at one picture's worth.
- **OpenAI** (`n`) and **Imagen** (`sampleCount`) ask for the batch in one request, up to the limit their API sets.

`MaxPictures` is 4 for owned models (a figure to set from measurements on the 10 GB card) and the API's limit for the
cloud models. Where it is 1, no count is offered.

### 6.2 Gen Image (New picker)

Gen Image gains a **How many** segmented choice (1–`MaxPictures`), shown only when the model can draw more than one.

- **One:** unchanged. The picture is drawn into the folder under its name and opened.
- **More than one:** the pictures are drawn as drafts, and an Images page opens on the batch with the variations
  strip. **Keep** saves the chosen picture into the folder under the name given. **Keep all** saves them as
  `name 1`, `name 2`, and so on. **Discard** keeps none and closes the page. The drafts are deleted once the batch is
  kept or discarded; their records stay in the history, so any of them can be drawn again exactly.

### 6.3 The variations strip (canvas)

Generate layer, Fill, Expand and Change each gain the same **How many** choice. The pending area above the canvas
(`CanvasPictures.Pending`) becomes the **variations strip**:

- Thumbnails fill in as each picture arrives, with placeholders for the rest and a Stop button.
- The selected variation is **previewed in place** on the canvas: laid out as its layer would be, in its area and
  through its mask for an edit, but not yet part of the document. The first one to arrive is selected.
- ← and → move between variations. **Keep** (Enter) lays the chosen one as the layer, as one undo step. **Keep all**
  lays them all as a group, with only the chosen one visible. **Discard** (Esc) drops the batch. **More** draws
  another batch with the same settings and adds it to the strip.
- A batch waiting to be chosen from is an unsaved edit of its page (`IEditedPage.HoldsUnsavedEdits`). Saving the page
  (`SaveEditsAsync`) keeps the chosen one, and so does closing it — on a canvas the one shown is laid at once, its
  layer already read; a folder's batch page saves it there. A batch with nothing to choose yet is let go.

With a count of one, nothing changes: the picture arrives straight onto the canvas.

The strip is a view-model (`VariationStrip`) in the Images feature, the same for a canvas and for a folder's batch
page: each is its home (`IVariationsHome`), which says where a picture is shown, kept or let go. One picture on its way
is a strip of one, kept as soon as it lands. The in-place preview (`LayeredSession.ShowPreview`) goes through the
compositor as a transient layer, never saved or put in the history, so the preview and the kept layer are drawn by the
same code.

## 7. History

### 7.1 Store

Every record is added to the workspace's history: `GenerationHistory`, owned by the runtime's `AIService` and kept
under `Contexts\<name>\generations\`. That is the same scope as conversations: a workspace's history is its own.

- **`index.jsonl`:** one line per picture, holding the `MadeWith` (as the same properties its XMP carries) plus the
  path the picture was saved at — a draft's path until it is kept somewhere else — whether it was kept, and whether it
  is pinned. A variation laid on a canvas or saved from a batch is marked kept.
- **`thumbs/<id>.webp`:** 256-pixel thumbnails, so an entry still shows after its file has moved or gone.
- Entries are capped by *Pictures kept in history* (default 2,000). The oldest unpinned entries go first, and pinned
  ones are never dropped.
- The contract is `IGenerationHistory` in `Features.Common`, reached through `IAIService.History`. It offers
  `Query(text, model, kind, since)`, `Pin`, `Forget`, `Clear` and `Changed`.
- *Keep a history of what I make* (on by default) turns recording off. Turning it off doesn't clear what is there.
- Both settings are one global AI setting, `GenerationHistoryConfig` in Session, shown in Options as *Generation
  history* beside the other AI settings and handed to each runtime's `AIService` as `SecurityConfig` is. The setting is
  global; each workspace's history stays its own.
- Every picture is recorded where it is kept (`PictureKeeping.KeepAsync`), through the `GeneratedFiles` the picture
  tools already save with, so Gen Image, the canvas, and the assistant's tools all record the same way.

### 7.2 The History page

**History** opens an Images page over the history's entries, using the views the page already has (Album, Explore,
Carousel) with a list as the source instead of a folder (`images-open-actions` already opens a selection). It is
opened from:

- a History button in Gen Image's options;
- the variations strip;
- the canvas's toolbar, beside Made with;
- the Images page's own toolbar, whenever the workspace has a history.

Above the album sits a filter bar: text (searched over prompts), model, kind, and date range. Each entry offers
Recall, More like this, Open, Show in folder, Pin and Forget. An entry whose file is gone shows its thumbnail, marked
*not saved* or *moved or deleted*, and offers Recall and More like this only — for an edit only while its picture is
still there, since an edit is recalled onto the picture it made.

## 8. Generation settings

### 8.1 Catalog and host

`HostedSampler` gains `StepRange (Min, Max)` and `GuidanceRange (Min, Max)`, set per model in the catalog to ranges
that are safe for that model. A model with a fixed schedule (a distillation, for example) has no range and offers no
choice. `HostedLora` gains `StrengthRange` beside its default strength. A distillation LoRA brings its own sampler and
offers no steps or guidance, just as it says today that it takes no negative prompt.

`Draw` gains `Steps` and `Guidance`, both optional, where null means the model's own. The host refuses a value outside
the catalog's range with `HostErrorKind.Invalid`. `MossDrawing` and the other samplers read the request's values
before falling back to the model's.

### 8.2 Contract

- `ImageSettings` gains `Steps: SettingRange?` and `Guidance: SettingRange?`. Each `SettingRange(Min, Max, Default)`
  is offered when non-null.
- `ImageLora` gains `Strength: SettingRange?`.
- `ImageGenerationRequest` gains `Steps`, `Guidance` and `LoraStrength`, and `ImageSettings.Refusal` checks each.
- `PictureChoices`, `PictureLora`, `PictureAsked` and `PictureEditAsked` mirror these.

The cloud providers offer none of them. Their quality settings are already the `Detail` choice.

### 8.3 Interface

Gen Image and the four canvas panels gain a **More settings** expander, with:

- **Steps:** a number box whose placeholder shows the model's own value and whose range is shown under it.
- **Guidance:** labelled *How closely it follows the prompt*, laid out the same way.
- **LoRA strength:** a slider, shown while a LoRA is chosen and it has a range.
- **Reset to model's own.**

The expander is shown only when the model offers at least one of these settings.

Gen Image also **remembers the last settings used for each model**: quality, aspect, resolution, detail, LoRA,
strength, steps, guidance and count, but not the prompt or seed. They are kept as an Images setting and are global,
like other feature settings.

## 9. The assistant

The assistant's tools are shaped for a model, not a person:

- **`generate_image` and `edit_image`** gain `count` (up to `MaxPictures`), plus `steps`, `guidance` and
  `lora_strength` where the model offers them, with their ranges in the parameter descriptions. The result lists each
  picture's path and the seed it was drawn from, as text, so the assistant can reuse a seed without seeing the
  picture.
- **`generate_layer` (Artist)** gains `count`. A count above one puts the batch in the variations strip for the person
  to choose from, and the result says so. The assistant never chooses for the person.
- **`picture_history` (new):** takes `query`, `model`, `kind` and `limit` (default 10), or a `path`. It returns one
  compact line per entry (id, when, kind, model, prompt cut to 120 characters, seed, path, and whether the file still
  exists), or the full record for a path. It reads only. To redraw, the assistant calls `generate_image` with the
  recalled values.
- **Images `get_context`** includes the open picture's `MadeWith`, in brief, when it has one.

## 10. Reading other apps' pictures

Recall also works on pictures made elsewhere:

- From **A1111 and Forge**: the PNG `parameters` text (prompt, negative prompt, steps, CFG, seed and size).
- From **InvokeAI**: the PNG `invokeai_metadata` JSON (positive and negative prompt, seed, steps, `cfg_scale`, width
  and height).

`PngMetadata` already reads PNG text chunks. A small reader for each source maps what it finds onto a `MadeWith`,
with `Model` set to the foreign model's name, marked as not one of ours. Recall then fills in what the current model
offers, and its note says the same seed won't draw the same picture on a different model. ComfyUI is left out: its
metadata is a node graph, and the prompt can't be found reliably within it.

## 11. Phases

Each phase ships on its own and leaves the product whole.

| Phase | Delivers | Depends on |
|---|---|---|
| **A. Generation settings** | §8 end to end: catalog ranges, `Draw`, contract, the More settings expander, remembered settings, and the assistant's parameters. | Nothing. Can run in parallel with B. |
| **B. How it was made** | §4 (`MadeWith`, `Used`, int seeds, the move to Media, XMP writing, layer and ORA) and §5 Recall from the open picture and a layer. | Nothing. |
| **C. Variations** | §6: contract, host batching, OpenAI and Imagen batching, the Gen Image count, the variations strip, `count` for the assistant, and More like this. | B (records per variation, and More like this). |
| **D. History** | §7 store and page, `picture_history`, and Recall and More like this from entries. | B, plus C for the strip's History button. |
| **E. Other apps' pictures** | §10. | B. |

### 11.1 Product-tree nodes

Slugs are checked for collisions before they are added.

- Under `images-gen-image`: `images-gen-settings` (Steps, guidance and LoRA strength) and `images-gen-count` (How
  many).
- Under Images > Functionality: `images-made-with` (Made with, Recall, More like this), `images-variations` (the
  variations strip), `images-generation-history` (store and page) and `images-foreign-recall` (§10).
- Under Images > Artist > Assistant tools: `generate_layer`'s count, on its existing node.
- Under `agent-generation-tools`: `agent-generation-picture-history`.

### 11.2 Tests

- **Leaf units:**
  - `MadeWith` round-trips through XMP in PNG, JPEG and WebP, with unknown fields kept and an existing packet merged.
  - An empty seed is reported as a non-negative `int`.
  - Variation seeds run `s…s+n−1`.
  - The default `GenerateImagesAsync` loop works, and the picture check drops a refused variation.
  - The host refuses out-of-range steps and guidance.
  - A distillation LoRA offers no steps.
  - Recall maps a record onto `GenerateImageOptions` and names what it dropped.
  - History appends, pins, forgets and drops past its cap.
  - OpenRaster round-trips `nexaflow:made`.
  - The A1111 and InvokeAI readers work.
- **Host:** a `Draw` with `Count = 3` reads the prompt once and streams three `Drawn` replies with seeds `s, s+1, s+2`.
  The same seed redraws the same picture, as `ImageModelTests` checks today.
- **Journeys:**
  - `ImagesGenerate_Journey` grows a step: draw three, keep one, and the folder holds one picture whose Made with
    flyout shows its seed.
  - `ImagesAiEdits_Journey`: Fill with two variations, step through them, keep the second, and undo removes it in one
    step.
  - A new `ImagesHistory_Journey`: Recall from history fills Gen Image, and More like this draws a batch.
  - Every new button gets an AutomationId, named by these journeys.

## 12. Assumptions

These are named so they can be corrected before building:

1. History is per workspace, like conversations, not global.
2. Variations nobody kept aren't saved. Their records and thumbnails stay in the history, and any of them can be drawn
   again exactly from its seed.
3. The variation limit for owned models is 4 until it is measured on the 10 GB card.
4. Remembered Gen Image settings are global, like other feature settings.
5. The XMP namespace URI is under the project's site (`https://smile-forge.github.io/nexaflow/ns/made/1.0/`).

## 13. Out of scope

- **Video.** `MadeWith` is shaped to take a clip later (`Kind` and the record's version), but Gen Video and its
  history aren't part of this change.
- **PSD.** Photoshop files don't carry the record.
- **Node workflows, regional prompts, and structure guidance (sketch, depth, edges).** These are separate changes.
  Structure guidance is the next candidate.
- **Importing models or LoRAs.**
- **ComfyUI metadata** (§10).
