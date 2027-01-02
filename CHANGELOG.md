# Changelog

All notable changes to SpawnDev.SpawnJS.

## SpawnDev.SpawnJS 3.0.26 - not released

- **Added: `Sha256` (Toolbox), a SHA-256 that goes on part by part on the thread that calls,** for a shared worker, where no other worker can be started and so `Sha256Worker` has none. The same WebAssembly, about
  350 MB/s (i7-4770, Chrome). .NET's `IncrementalHash` and `SHA256.HashDataAsync` keep all they are given in memory until the end when they run in a browser, and fail with files of 0.5 GB and more.

## SpawnDev.SpawnJS 3.0.25 - 2027-01-01

- **.NET goes on in a hidden page, and faster in a visible one** (`SpawnJSRuntime.StepsByMessage`, on by default in browsers). Each `Task.Run` and each queued continuation waited for a page timer: 4 ms when they follow each other, and about one a
  second in a hidden page in Safari and Firefox, where a download of 7 seconds was not done after two minutes. They go by a message now, which has neither limit. `Task.Delay` and other timers with a delay stay as they were.
  A download of 644 MB in a hidden page (two runs each): Safari 27 more than 120 -> 8 to 11 s, Safari 18.4 more than 120 -> 17 to 23 s, Firefox 162 45 -> 15 to 21 s. Visible pages took as long as before in that download; 200 times a promise and `Task.Run` in Chrome 825 -> 24 ms.

## SpawnDev.SpawnJS.Blazor 3.0.25 - 2027-01-01

- **Built on SpawnDev.SpawnJS 3.0.25; no change of its own.**

## SpawnDev.SpawnJS.Blazor 3.0.24 - 2026-12-29

- **Built on SpawnDev.SpawnJS 3.0.24; no change of its own.**

## SpawnDev.SpawnJS 3.0.24 - 2026-12-29

- **New: a page can lend its reading workers to a shared worker,** which can have none of its own: `OPFSRangeReader.LendWorkersAsync()` in the page, `OPFSRangeReader.BorrowWorkers(port, lock)` in the shared worker. Its readers, also open ones, use them then instead of blob slices. When the page is closed they go on with the next page's workers or with slices, and no read fails. In Chrome, 40 ranges of 0.45 MB took a shared worker 6 to 7 ms this way, against 23 to 25 with slices. On a cross-origin isolated page the gain is much smaller (about 20 ms).
- `OPFSRangeReader` on blob slices (a shared worker, a page without workers) asks all files of a read at once whether they have changed, not one after another: about a tenth less time for 40 ranges of 0.45 MB (measured in plain Javascript).

## SpawnDev.SpawnJS.Blazor 3.0.23 - 2026-12-27

- **Built on SpawnDev.SpawnJS 3.0.23; no change of its own.**

## SpawnDev.SpawnJS 3.0.23 - 2026-12-27

- **Added: `Sha256Worker` (Toolbox), a SHA-256 that goes on part by part in a worker of its own,** for files that are too large for `crypto.subtle.digest`, which wants everything at once. The bytes stay in
  Javascript; its state (at most 104 bytes) can be kept, to go on later or in another page. About 220 MB/s on a PC of 2013. When it cannot run it throws, which means "not checked" and never "damaged".
- **Fixed: `FileSystemHandle.Move(directory)` failed in Safari** ("Not enough arguments"), which knows only the form with a directory and a name. The entry's name is handed over now. `Move(name)`
  still needs Chrome or Firefox: use `Move(directory, name)`.

## SpawnDev.SpawnJS.Blazor 3.0.22 - 2026-12-24

- **Built on SpawnDev.SpawnJS 3.0.22; no change of its own.**

## SpawnDev.SpawnJS 3.0.22 - 2026-12-24

- **Fixed: in Safari every file written with `Write`, `WriteJSON`, `Append` or `FileSystemHandleWritableStream` left a second file as big as itself on the disk,** also when only a few bytes were appended (measured by Lore with 200 MB in
  Safari 27.2: one more copy for each `close()`). Neither the page nor the user finds these files, and they stay after the file was removed and Safari was ended ([WebKit bug 337393](https://bugs.webkit.org/show_bug.cgi?id=337393), [test page and measurements](https://github.com/LostBeard/safari-opfs-leftover-files)). They write through `OPFSFileWriter`'s worker there now,
  with the same promise as before: the file has its old bytes until the new ones are whole. Chrome and Firefox clean up after themselves and are used as before. Files that were left already stay. While a file is written, and after a page that
  was ended in the middle, a directory in Safari can show `name.<32 hex digits>.writing`: skip names that end with `OPFSFileWriter.Ending`; the next writer of the name removes it, or `OPFSFileWriter.RemoveUnfinished(directory)`.
  `FileSystemFileHandle.CreateWritable()` is the browser's own function and leaves its files as before.
  What it costs: a small file takes longer in Safari, a big one does not. On GitHub's Intel Mac a file of 16 KB takes 13 ms instead of 2, one of 3.5 MB 26 instead of 11, and 128 MB in pieces of 1 MB 0.36 to 0.5 s
  instead of 0.87 to 1.2; on its Apple silicon Mac 7 to 11 ms instead of 1, 14 instead of 3.5, and 0.16 s instead of 0.15.
- **New: `OPFSFile`, a file that is read and written in place,** at any position, in every browser: `Open(directory, name, length)`, `Write`, `Read`, `SetLength`, `Flush`, `CloseAsync`. It uses a sync
  access handle in a small worker and never `createWritable()`, which copies the whole file for each change. What is asked is done in that order: `Flush` covers every write called before it, and fails if one of them has failed. A file that another
  page has open gives a `JSException` with the name "NoModificationAllowedError" in every browser. (Asked for by Seven, for WebTorrent)
- **Both work in a shared worker in Safari too.** It can start no worker of its own, but it has sync access handles itself (measured by Lore, Safari 27 and 26.4, macOS and iOS), so the worker's script runs right there. A shared worker in Chrome
  has neither: `OPFSFileWriter` uses `createWritable()` there, which leaves nothing in Chrome, and `OPFSFile` throws a `NotSupportedException`.
- **Fixed: `FileSystemHandleWritableStream.SetLength` did nothing once something had been written,** and `SetLengthAsync` failed: the stream was still locked by its own writer.
- **Fixed: `FileSystemHandleWritableStream.Close()` did nothing,** so a plain `using`, or a `StreamWriter` that ends the stream it writes to, never wrote the file. It starts the commit now; a later
  `CloseAsync` or `await using` waits for that same commit, and gets its error. After a write that failed, `await using` leaves the error of the write alone.
- **Fixed: `BlobStream`, `OPFSStream` and `OPFSyncStream` never reached `Dispose(bool)` when they were disposed,** so a class derived from `BlobStream` could not clean up, and `IsDisposed` stayed false. (Found by Lore)
- **`OPFSStream`: an error while a written file is closed, such as a full disk, is thrown by `DisposeAsync`.** It was dropped, and the file was not there.
- `OPFSFileWriter` looks for unfinished files of a directory once and not for every file it writes, which took longer the more files there were.
- New: `OPFSFileWriter.UsesWorkerFor(handle)` says whether `createWritable()` would leave files in this browser, and `OPFSFileWriter.SetLength`.
- An error in the writer's worker has the browser's error as `InnerException`, a `JSException` with its `Name`.

## SpawnDev.SpawnJS.Blazor 3.0.21 - 2026-12-24

- **Built on SpawnDev.SpawnJS 3.0.21; no change of its own.**

## SpawnDev.SpawnJS 3.0.21 - 2026-12-24

- **New: `OPFSFileWriter` writes a file whose name has the bytes only once they are all there,** in pieces, at any position, from JS arrays or .NET's memory: `Create(directory, name, goOn)`, `Write`, `CloseAsync`, `AbortAsync`. In Chrome
  and Firefox it uses `createWritable()`. In Safari that leaves its temporary file on the disk after every `close()` ([WebKit bug 337393](https://bugs.webkit.org/show_bug.cgi?id=337393)), so there the writer uses a sync access handle in a
  worker, writes under another name and renames the file at the end. A page that ends in the middle leaves no short file under the name, and the next writer can go on with its bytes.
  Every writer has a file of its own, so two pages that write the same name do not disturb each other, and a Web Lock covers the moments in which such a file has no handle: Safari lets another page rename, and Safari 26 remove, a file
  that is being written. `OPFSFileWriter.RemoveUnfinished(directory)` removes what ended pages have left.
- **`OPFSRangeReader` reads through its workers in Safari too.** Safari (27 and 26, macOS and iOS) cannot send a file handle to a worker, so every reader fell back to blob slices there, which is right but slower for many small ranges.
  The reader asks the browser once (`structuredClone` of a handle) and gives the workers each file's path when it refuses. A file that another one of a different size has replaced meanwhile fails instead of giving wrong bytes.
- **Fixed: `OPFSRangeReader` could give wrong bytes, without an error, when a file was replaced after the reader was opened.** In Safari the blob slices did: it reads an old `File` of a file that has changed, where Chrome and Firefox
  refuse. In the workers a new file as long as the old one or longer went unnoticed (measured in Chrome). The reader compares size and time of change now, after a read through slices and when a worker opens a file, and throws. (Found by Lore.)
- **A call that is not awaited throws SpawnJS's `JSException` too.** It used to throw .NET's own (`System.Runtime.InteropServices.JavaScript.JSException`), which has no name, while an awaited call threw SpawnJS's. So
  `catch (JSException e) when (e.Name == "NotFoundError")` caught one kind of call and missed the other. Now both throw the same class, with `Name`, and `Message` without the name; .NET's exception is the `InnerException`, and `ToString()`
  shows both stacks. **Code that catches .NET's class for such calls has to change.** Javascript that throws `undefined` or `null` counts as an error now ("Unknown error"); .NET took it for success. Exceptions of .NET callbacks still come
  back as what they were.
- New: `FileSystemHandle.Move(directory, name)`, `Move(directory)` and `Move(name)`, for files of the origin private file system. The first form is the one that also works in Safari (measured by Lore).
- Documentation: `ReadableStream.PipeTo` into a file does not go through `FileSystemWritableFileStream.Write`, so 3.0.20's fix for Safari does not reach it. A stream whose chunks are parts of a buffer
  still stores whole buffers there; copy such chunks on the way (measured by Lore: twice the bytes in the file). The body of a small `fetch` came as whole buffers and was right.

## SpawnDev.SpawnJS.Blazor 3.0.20 - 2026-12-24

- **Built on SpawnDev.SpawnJS 3.0.20; no change of its own.**

## SpawnDev.SpawnJS 3.0.20 - 2026-12-24

- **Fixed: a read of `OPFSRangeReader` could wait forever in Firefox.** Firefox now and then cannot read a message that one worker sent to another through a port: the receiver gets a `messageerror`, and nobody
  listened for it. The reader's workers now report a message that was lost, and get it again; when an answer was lost, the read is asked for again. When that does not help, the read comes through blob slices. Rare, and what sets it off
  is not known: in Firefox 159 on macOS 5 of about 250 page loads with this reader's tests hung; a plain page without any of our code lost 2 of 20,000 messages once in Firefox 157 on Windows, and none of
  2.6 million in 159 on macOS. But a language model that reads its weights from storage sends dozens of messages for each word. Never seen in Chrome. The speed is the same.
- New: `OPFSRangeReader.LoseMessages(messages, answers)`, for tests.
- **Fixed: in Safari a view of a part of a buffer stored the whole buffer** ([WebKit bug 302733](https://bugs.webkit.org/show_bug.cgi?id=302733), [test page](https://github.com/LostBeard/safari-opfs-view-write)). Safari's `FileSystemWritableFileStream.write` writes all bytes under a typed array or `DataView`, 1,000 for a view of 200 of them (27 on macOS;
  iPadOS and iOS too). `FileSystemWritableFileStream.Write` and `FileSystemHandleWritableStream` hand such a view over as a copy of its own bytes now. The latter wrote .NET
  bytes as a view of the program's memory, so all of that memory went into the file. Whoever calls `GetWriter()` on such a stream has to do that themselves.
  Files that were written wrong stay wrong: delete them, or write them again. (Found by Lore on real Safari; the tests make Chrome write like Safari.)

## SpawnDev.SpawnJS.Blazor 3.0.19 - 2026-12-24

- **Built on SpawnDev.SpawnJS 3.0.19; no change of its own.**

## SpawnDev.SpawnJS 3.0.19 - 2026-12-24

- **`GPUAdapterInfo.IsFallbackAdapter`, and `GPUAdapter.IsFallbackAdapter` works in current browsers.** The specification moved the property from the
  adapter to its info; the adapter's property reads both places. (Asked for by Nog.)
- **New: `OPFSRangeReader.ReadRangesAsync(offsets, counts, into)` reads into a `SharedArrayBuffer` of the caller's,** which can be used for one read after another. A browser gives
  shared memory back late or never: every worker that wrote into it keeps it until its own next garbage collection. With `shared: true`, which takes new memory for every read,
  Chrome held 17 GB after 82 reads of 200 MB and then failed with `Array buffer allocation failed`; with one buffer for all reads it holds 0.6 GB. Who reads much should use
  this one; `shared: true` stays right for a few reads. After a call on a reader that was disposed meanwhile, the buffer must not be used again (workers may still write into it). Found with Qwen4 in ILGPU.ML
  (six answers in one page of Chrome, 29 GB of reads: at most 3.5 GB of the computer's memory).
  Tested in Chrome 159 on Windows and macOS; in Firefox 159 (Playwright's, macOS) through ILGPU.ML's tests; not in Safari.

## SpawnDev.SpawnJS.Blazor 3.0.18 - 2026-12-23

- **Built on SpawnDev.SpawnJS 3.0.18; no change of its own.**

## SpawnDev.SpawnJS 3.0.18 - 2026-12-23

- **Fix: reading, returning or calling a callable object whose prototype was replaced threw `bind is not a function`.** The tokenizers, processors,
  models and pipelines of Transformers.js are such objects: functions made with `Object.setPrototypeOf(fn, SomeClass.prototype)`. They have neither
  `bind` nor `apply`. They arrive as the object itself now, with all its members, and can be called. Ordinary functions still arrive bound to the
  object they were read from. (Found by Nog in SpawnJS.TransformersJS.)
- **New: `OPFSRangeReader.ReadRangesAsync(offsets, count, shared: true)` reads into shared memory.** The result is a `Uint8Array` over a
  `SharedArrayBuffer` of its own, and every worker reads straight into its places there; nothing is collected and copied. For large ranges that is
  more than twice as fast (40 ranges of 0.45 MB in the system's cache, Chrome: about 5 ms instead of 12). `CanShare` says whether shared reads get it:
  on a cross-origin isolated page while the reader is on sync handles; otherwise the result is an ordinary array. Some browser functions refuse
  shared memory (`TextDecoder.decode`, `new Blob`, `crypto.subtle.digest` and others, see the method's documentation). The calls without `shared` are
  unchanged. For the experts of Qwen4 in ILGPU.ML.
- **New: `OPFSRangeReader.ReadOnlyHandlesEnabled = false`** opens files the way Safari and Firefox do, where a sync handle locks its file for every other
  worker (to compare, or for tests).

## SpawnDev.SpawnJS.Blazor 3.0.17 - 2026-12-22

- **Built on SpawnDev.SpawnJS 3.0.17; no change of its own.**

## SpawnDev.SpawnJS 3.0.17 - 2026-12-22

- **New `Toolbox.OPFSRangeReader`: many small byte ranges of one or more OPFS files in one call, the bytes staying in JS.** The files form one
  address space (a model stored in parts), and a range may cross from one into the next. The ranges are read in small workers through read-only
  sync access handles, 8 of them unless `WorkerCount` says otherwise: a handle reads one range at a time, and a cold disk is only fast with several
  reads to do. Where that is not possible (no sync handles, a file locked by a writer, workers blocked) the reader uses blob slices, with
  the same results. An open reader locks the files it has read against writers until it is disposed. For the Qwen4 n-gram table in ILGPU.ML.
  Measured on a cold SATA SSD (11.8 GB in 88 files, rows of 72 bytes) with 1 / 4 / 8 / 16 workers: 16,384 rows 4.1-4.5 s / 1.2-1.3 s / 0.66-0.84 s /
  0.44-0.47 s, 16 rows 4.5 / 2.5 / 1.9-2.1 / 1.7 ms. The first calls after opening take longer (20-220 ms), since each file is opened at its first use.
- **Fix: `OPFSSyncStream.Read(byte[], int, int)` and `Write(byte[], int, int)` ignored offset and count.** A read filled the whole array from index 0
  and a write put the whole array into the file. Only synchronous calls in a dedicated worker were affected (also through `OPFSStream` there).
- **Fix: `ArrayBufferStream.Read(byte[], int, int)` applied the offset twice** (since the HeapView update of August): the bytes landed at 2 x offset, or
  the read threw. **`Create<T>(data, offset)` of `ArrayBuffer`, `SharedArrayBuffer`, `DataView` and `Uint8Array` threw for every offset but 0.**
- **Fix: `ArrayBuffer.Create<T>` returned an object that was already disposed** (both overloads, since the same update). **`DataView.Create<T>` and
  `SharedArrayBuffer.Create<T>` always threw** (`slice is not a function`, `set is not a function`): `HeapView.CreateCopy` to these two types works now.
- **Fix: `TypedArray.Read` / `Write` with a range outside the array** throw the `IndexOutOfRangeException` they only created before.

## SpawnDev.SpawnJS.Blazor 3.0.16 - 2026-12-18

- **Built on SpawnDev.SpawnJS 3.0.16; no change of its own** (lockstep again after the 3.0.15 security release).

## SpawnDev.SpawnJS 3.0.16 - 2026-12-18

- **Web Bluetooth discovery overloads (the Web Bluetooth draft makes the UUID optional; MDN shows one form only).** New:
  `BluetoothRemoteGATTServer.GetPrimaryServices()`, `BluetoothRemoteGATTService.GetCharacteristics()` (no UUID: every accessible entry,
  called with ZERO JS arguments) and `BluetoothRemoteGATTCharacteristic.GetDescriptors(string)` (all matches for a UUID). Reported by the
  TagLink app, which had to call the JS methods directly.
- **Numeric UUID aliases:** `uint` overloads (passed to JS as a number, e.g. `0x180Fu`) of `GetPrimaryService(s)`, `GetCharacteristic(s)`,
  `GetDescriptor(s)` and `BluetoothUUID.GetService` / `GetCharacteristic` / `GetDescriptor`.
- **Included services:** `BluetoothRemoteGATTService.GetIncludedService(uuid)` and `GetIncludedServices()` / `(uuid)` (browser support varies).
- **Advertisements:** `BluetoothDevice.WatchingAdvertisements`; `BluetoothAdvertisingEvent.Name`, `Appearance`, and `RSSIOrNull` /
  `TxPowerOrNull` (null when the advertisement has no reading; `RSSI` / `TxPower` read that as 0, unchanged).
- **Service data filters:** `BluetoothDeviceFilter.ServiceData` (`BluetoothServiceDataFilter`: service, `dataPrefix`, `mask`). The docs of
  `BluetoothDeviceFilter.Services` and `BluetoothDeviceOptions.OptionalServices` say a numeric alias goes in as its full UUID string,
  `BluetoothUUID.GetService(0x180Fu)` (the lists stay string lists, so existing code is unchanged).
- **`Bluetooth.OnAvailabilityChanged`**, and the docs of the parameterless `Bluetooth.RequestDevice()` now say browsers reject it with a
  TypeError (filters, or acceptAllDevices: true, are required).
- Tests: BluetoothOverloadTests (a JS stub records each call's method, argument count and first argument: zero arguments for the
  enumerating forms, one unchanged string or number for the filtered ones; typed arrays of results; a rejected promise reaches the caller;
  `RequestDevice` options reach JS with `dataPrefix` / `mask` as Uint8Arrays, for manufacturer and service data filters; the numeric
  `BluetoothUUID` lookups, skipped where the browser has no Web Bluetooth, e.g. Firefox).
  Red check: passing null in `GetPrimaryServices()` fails it (`n: 1`, expected 0).
- `BluetoothServiceDataFilter` added to ILLink.Descriptors.xml (Tools/GenerateTrimDescriptor.cs; the suite's Trimming.DescriptorListsEveryWrapper caught it).

## SpawnDev.SpawnJS.Blazor 3.0.15 - 2026-12-13 - security: ASP.NET Core 10.0.16

- **Microsoft.AspNetCore.Components.Web and .WebAssembly 10.0.0 -> 10.0.16.** They bring Microsoft.Extensions.Validation
  (via Components.Forms), vulnerable below 10.0.16 (CVE-2026-136568 / GHSA-rqwp-67g9-2w53, ASP.NET Core denial of service;
  consumers saw NU1903). No code change. Still on SpawnDev.SpawnJS 3.0.14: SpawnJS itself takes no ASP.NET Core dependency,
  so it is not re-released; the next SpawnJS release is 3.0.16, with SpawnJS.Blazor 3.0.16 in lockstep again.

## SpawnDev.SpawnJS.Blazor 3.0.14 - 2026-12-11

- **Built on SpawnDev.SpawnJS 3.0.14; no change of its own.**

## SpawnDev.SpawnJS 3.0.14 - 2026-12-11

- **NEW: `HTMLSelectElement` and `HTMLOptionElement` wrappers** (value, type / multiple, options, selectedOptions, selectedIndex,
  length, item / add / remove, validity; option value / text / label / selected / defaultSelected / disabled / index). For
  SpawnDev.SpawnJS.RazorRenderer's `<select>` / `<option>` handling (bound values, `<select multiple>`). Trim descriptor
  regenerated (635 wrappers). Tests in `FormElementTests` (3); suite 306/0, trimmed 305/0 (1 skip by design).
- **NEW: `ShadowRoot.ActiveElement`** (the focused element inside a shadow tree) and **`Element.GetAttributeNames()`**.
  For RazorRenderer's focus restore and markup `<script>` handling. Test in `FormElementTests`.

## SpawnDev.SpawnJS.Blazor 3.0.13 - 2026-12-02

- **Built on SpawnDev.SpawnJS 3.0.13; no change of its own.**

## SpawnDev.SpawnJS 3.0.13 - 2026-12-02

- **`Array<T>` is `IEnumerable<T>` again: `foreach` and LINQ work without `.ToArray()` first.** The enumerator reads the
  whole array in ONE interop call when enumeration starts (a snapshot, the same as iterating `ToArray()`), not one call
  per element as the old commented-out enumerator did. The indexer, `GetItem` and `At` still read live. `Array<T>` still
  marshals as the live JS reference (`SpawnJSObjectMarshaller` wins over `IEnumerableMarshaller`; covered by a test).
- **Ranged `ToArray(start, count)` / `ToList(start, count)` on `Array<T>` and `Array.ToArray<T>(start, count)` are one
  JS `slice()` call**, marshalled as a single array, instead of one `at(i)` call per element: 70x faster for 2,000 ints
  (14.10 ms vs 0.20 ms). Behaviour change at the edges: a negative `start` or `count` now throws
  `ArgumentOutOfRangeException` (it used to read from the end via `at()`), and a range past the end returns only the
  elements that exist (it used to pad with `default`).

## SpawnDev.SpawnJS.Blazor 3.0.12 - 2026-11-27

- **Built on SpawnDev.SpawnJS 3.0.12; no change of its own.** SpawnJS.Blazor was not released for SpawnJS 3.0.9, 3.0.10
  or 3.0.11, so its package still declared SpawnDev.SpawnJS >= 3.0.8 and NuGet resolved 3.0.8 for every Blazor app that
  did not reference SpawnJS directly: none of the 3.0.9-3.0.12 fixes below reached them (an app upgrade showed 3,200
  CA1416 warnings, 45 with a direct SpawnJS 3.0.12 reference). Found by Bones upgrading SpawnScene. SpawnJS.Blazor is
  released with every SpawnJS release from now on (comment at its `<Version>`).

## SpawnDev.SpawnJS 3.0.12 - 2026-11-26

- **`SpawnJSRuntime.AppBaseUri` works under Node** (a .NET WebAssembly console app). It was `""` there, so anything built on
  it (a library's `_content/` script, a worker URL) had no base. Two causes in `SpawnJSInterop.appRootFromLoadUrl`: it read
  `self?.location`, and `self` is not declared in Node (`?.` does not guard an undeclared name: a `ReferenceError`, caught
  and reported as no base); and it built the root from `url.origin`, which is the string `"null"` for the `file:` URLs Node
  loads the app from. The root is now resolved against the load URL itself (the same string as before for http and https).
  New `AppRoot` test cases for `file:` URLs. Found by SpawnDev.ILGPU's headless Node test host.

## SpawnDev.SpawnJS 3.0.11 - 2026-11-25

- **No CA1416 warnings in a browser app that calls SpawnJS.** SpawnJS is marked browser-only, and an app's own assembly was
  not, so a fresh `dotnet new blazorwasm` app warned at `AddSpawnJSRuntime()`, `AddSpawnJSRuntime(out var JS)` and
  `JS.IsWindow`. The package now carries `build` / `buildTransitive` targets that mark the app's own assembly browser-only:
  only executable projects of the two browser SDKs (`Microsoft.NET.Sdk.BlazorWebAssembly`, `Microsoft.NET.Sdk.WebAssembly`),
  not class libraries, servers or prerender hosts. Opt out with `SpawnJSSupportedPlatformAttribute=false`; not applied with
  `GenerateAssemblyInfo=false`. (Found and first written by Bones, 2026-11-24.)

## SpawnDev.SpawnJS 3.0.10 - 2026-11-16

- **FIX (trimmed apps, 3.0.9 only): `ArgumentException: Arg_GetMethNotFnd` writing an options class.** 3.0.9's trim
  descriptor kept only wrapper constructors, on the assumption that the generated codecs name every POCO accessor. They
  name only the types this library passes at its own call sites. A derived options class passed where its base or a
  Union is declared is named by nobody: `SubtleCrypto.ImportKey` takes a Union of `CryptoImportParams`, so
  `EcKeyImportParams` was written by reflection with its getters trimmed (SpawnDev.SpawnJS.Cryptography's ECDH import,
  found re-releasing it on 3.0.9). The descriptor now also keeps the accessors and constructors (`preserve="methods"`,
  `required="false"`) of the 362 POCOs of the wrapper namespaces. Demo's trimmed SpawnDev.SpawnJS.wasm: 1,963,797 ->
  1,981,717 bytes (+18 KB; 3.0.8 was 2,613,017), 0 trim warnings.
- Tests: `Trimming.LibraryPocoAsObject` (an EcKeyImportParams passed as object, which erases the static type the way the
  Union does; red-checked: Arg_GetMethNotFnd trimmed with the 3.0.9 descriptor) and `Trimming.DescriptorListsEveryWrapper`
  now also requires every POCO (red-checked: 362 missing). Suite 296 / 0 untrimmed and 295 / 0 / 1 trimmed, each with
  and without generated codecs.

## SpawnDev.SpawnJS 3.0.9 - 2026-11-16

Released to nuget.org: the two 3.0.9-local entries below (SpawnDev.SpawnJS.Blazor stays 3.0.8: no change since). Final
suite on the released code: 295 / 0 default, 295 / 0 with ?nocodecs, 294 / 0 / 1 trimmed (the descriptor check skips).
Bones' spawndev.com on 3.0.9-local.2: trimmed SpawnDev.SpawnJS.wasm 1,533 -> 1,325 KB brotli, site tests 50 / 50.

### 3.0.9-local.2

- **Trimmed apps are about 650 KB smaller.** The embedded `ILLink.Descriptors.xml` kept EVERY member of every wrapper an
  app kept (`preserve="all"` on `SpawnDev.SpawnJS.JSObjects*`, a change no commit message explains; the file's own comment
  still described `preserve="methods"`). It now keeps only the public constructors of each kept wrapper, the one thing the
  trimmer cannot see (the marshaller builds a wrapper reached as an array / list element, a Task result or a POCO member
  through `Activator.CreateInstance`). The demo's trimmed `SpawnDev.SpawnJS.wasm`: 2,613,017 -> 1,963,797 bytes (-24.8%),
  0 trim warnings. POCO accessors need no entry: the generated codecs name them.
- The descriptor lists the 633 wrapper types explicitly, generated by `Tools/GenerateTrimDescriptor.cs` (rerun after
  adding a wrapper). A namespace wildcard cannot select constructors of wrappers only: it also hits the enums, static
  classes and async state machines there (IL2009 warnings in every trimmed app).
- Tests: `SpawnJS.TestRunner --trimmed` runs the suite against a trimmed Release publish of the demo, served by a local
  HTTP server. New `Trimming.*` cases: built-in wrappers used nowhere else, read as an array element and as a list element
  (both fail trimmed when their entries are removed), an app-defined wrapper as a POCO member, and
  `Trimming.DescriptorListsEveryWrapper`, which fails untrimmed, naming the types, when a wrapper is missing from the
  descriptor. Suite 295/0 untrimmed and 294/0/1 trimmed (the descriptor check skips: the trimmer removes the file), each
  with and without generated codecs.
- Known, unchanged: an APP-defined wrapper reached only as an array / list element still needs the app to keep its
  constructor in a trimmed publish (the old descriptor did not cover app types either).

### 3.0.9-local.1

- **NEW: WebAuthn JSON converters** (for spawndev.com passkeys with Fido2NetLib; any server speaking the standard base64url
  JSON). `PublicKeyCredential.ParseCreationOptionsFromJSON(string json)` / `ParseRequestOptionsFromJSON(string json)` (and
  overloads taking a parsed SpawnJSObject) return `ParsedPublicKeyCredentialCreationOptions` / `...RequestOptions`, JS-held
  objects whose ArrayBuffers never cross into .NET; `CredentialsContainer.Create(parsed, signal)` and
  `Get(parsed, mediation, signal)` take them; `PublicKeyCredential.ToJSON()` / `ToJSONString()` give the response JSON to
  POST; `PublicKeyCredential.IsJSONSupported`. `PublicKeyCredential<TResponse>` now derives from a new non-generic
  `PublicKeyCredential` holding RawId, AuthenticatorAttachment and the statics (no change for existing callers).
- Tests: `WebAuthnTests` (4), including a real registration + authentication through these calls; SpawnJS.TestRunner adds
  a CDP virtual authenticator (ctap2, internal, resident key, user verification) to its page. Full suite 291/0.

## SpawnDev.SpawnJS 3.0.8 - 2026-11-05

Released to nuget.org: the two 3.0.8-local entries below (SpawnDev.SpawnJS.Blazor stays 3.0.7: no code change since).
`WindowAudio` verified in Chrome on Windows 11 (10.0.26200, Chrome 156): with `WindowAudio = Window` the share picker offers
"Also share app audio", and with only that on, an app sharing a window heard that window's own pulses 16/16 and another
process's 0/17 (AssistZ lab test). Chrome on Windows 10 (19045) does not offer it, so there the option does not isolate.

### 3.0.8-local.2

### Added
- **`DisplayMediaStreamOptions.WindowAudio`** (`WindowAudioPreferenceEnum`: `exclude` / `system` / `window`): which audio
  getDisplayMedia offers with a WINDOW capture (Chromium, about Chrome 141). `window` keeps other applications' sound (voice
  chat, music) out of a shared game window. Asked by Riker for AssistZ. Live suite: `EnumString.DisplayMediaStreamOptions
  windowAudio strings` (each value crosses as its string; unset stays absent). SpawnDev.BlazorJS has the same member (041a72f).

### 3.0.8-local.1 (2026-11-02)

### Fixed
- **WebCodecs chunk types and two Web Audio options crossed to Javascript as NUMBERS.** `EncodedAudioChunkInit.Type`,
  `EncodedVideoChunkInit.Type` and `GainNodeOptions.ChannelCountMode` / `ChannelInterpretation` were plain enums, which
  SpawnJS writes as their number, so `new EncodedAudioChunk(init)` threw ("The provided value '0' is not a valid enum value
  of type EncodedAudioChunkType") and a GainNode got `channelCountMode: 1`. They are now `EnumString<T>?`, the library's
  way for an enum that is a Javascript string (as `AudioNodeOptions` already was). `EncodedAudioChunk.Type` /
  `EncodedVideoChunk.Type` read through `EnumString<T>` and still return the enum. Assigning an enum value
  (`Type = EncodedAudioChunkType.Key`) compiles as before.
- The `[JsonConverter(typeof(JsonStringEnumConverter))]` attributes on `EncodedAudioChunkType`, `EncodedVideoChunkType` and
  `GPUStencilOperation` are removed: SpawnJS enums carry no converter (SpawnJS does not marshal through JSON, and
  System.Text.Json's converter ignores `[JsonPropertyName]` on enum members anyway, so it would have sent "Key", not "key").
  Found by Geordi: AubsCraft's voice chat had to build its own init class to send "key".
- Test: `EnumStringWrapperTests` (live suite): an audio and a video chunk built from an init for both types, the browser's
  `chunk.type` and `.Type` read back; `GainNodeOptions` as Javascript sees it, and an unset value left out. All three fail on
  the 3.0.7 wrappers with the errors above. Live suite 286/286.

## SpawnDev.SpawnJS 3.0.7 / SpawnDev.SpawnJS.Blazor 3.0.7 - 2026-10-30

### Fixed
- **`MediaDevices.GetUserMedia(bool video, bool audio)` never opened a camera or microphone in a trimmed app.**
  It passed an anonymous `new { video, audio }`. The library is trimmable, so in a published (trimmed) app the
  object reached the browser without its members, and `getUserMedia` rejected it ("At least one of audio and video
  must be requested"). It now passes a `MediaStreamConstraints`. Found by Tuvok: SpawnDev.ILGPU.ML's
  `MediaStreamCapture.StartWebcamAsync` had never opened a camera in its published demo. Test: the `--blazor`
  runner mode publishes the Blazor demo trimmed, launches Chrome with a fake camera, and checks that
  `GetUserMedia(true, false)` returns one video track. That check failed with this exact message before the fix.
  Live suite 283/283.
### Release
- `SpawnDev.SpawnJS.Blazor` 3.0.7 has no change of its own; it is rebuilt so Blazor apps get the 3.0.7 core.
- The other SpawnJS-based packages are not re-released: an app that calls `GetUserMedia(bool, bool)` can reference
  SpawnJS 3.0.7 directly. SpawnDev.ILGPU 5.4.13 depends on it.

## SpawnDev.SpawnJS 3.0.6 / SpawnDev.SpawnJS.Blazor 3.0.6 - 2026-10-27

### Fixed
- **With `EnableIDisposableWatcher` on, every wrapper paid for formatting a stack trace.** `SpawnJSObject`,
  `SpawnJSObjectReference` and `HeapView` stored `new StackTrace(true).ToString()` when created, so they can name
  where a leaked wrapper came from. Formatting a stack is ~20x the cost of capturing it in the WASM runtime. MEASURED
  in the live suite: per wrapper 0.03 ms with the watcher off, 3.2-6.5 ms with it on. In SpawnDev.Codecs' browser suite
  that was 250 ms-3 s per GPU call (one tiny buffer allocation 305 ms, a kernel launch 3 s); its WebP RGBA->YUV test
  ran ~8 s per 1x1 picture and timed out after 11 minutes, and ran in 3 s with the watcher off. The wrappers now keep
  the `StackTrace` (frames, with file info where the runtime has it) and the leak report formats it:
  0.27 ms per wrapper with the watcher on. New overload `IDisposableFinalizerAlert(obj, StackTrace)`; the `string`
  one stays. Tests: `DisposableWatcher cost per wrapper` (fails over 1 ms per wrapper; 6.5 ms before the fix) and
  `DisposableWatcher names the creation site of a leaked wrapper` (both red on the old code). Full suite 283/283.

### Release
- `SpawnDev.SpawnJS.Blazor` 3.0.6 has no change of its own; it is rebuilt so Blazor apps get the 3.0.6 core.
- The other SpawnJS-based packages are not re-released: the fix only matters with the watcher on, and an app that turns it on can reference SpawnJS 3.0.6 directly.

## SpawnDev.SpawnJS.Blazor 3.0.5 - 2026-10-27

### Release
- No change of its own; it is rebuilt so Blazor apps get the 3.0.5 core (the JSTape fix below). 3.0.4 depended on
  SpawnJS 3.0.4.

## SpawnDev.SpawnJS 3.0.5 - 2026-10-26

### Fixed
- **A call whose arguments outgrew one tape segment allocated memory quadratic in its size, and a big one ran the
  browser out of memory.** When the frame being written did not fit, `JSTape.EnsureCells` moved it to a new segment
  sized to just fit (`used + cells`), so past the first 8192 cells (64 KB) nearly every following write moved it
  AGAIN, into another pinned segment the size of the whole message, and none of them was freed. MEASURED on the
  desktop (the tape driven directly): a 250,000-character string followed by 3,000 small writes allocated 1,500 MB in
  3,002 segments; the frame now grows geometrically (at least double), and the same message allocates 1.9 MB in 3
  segments (100,000 small writes: 7.6 MB in 5). Found through SpawnDev.ILGPU's WebGL backend (Geordi, SpawnDev.Codecs):
  42 tests died with `OutOfMemoryException` in `JSTape.Segment..ctor` on the first `Worker.PostMessage` of a dispatch
  that carried a 6,816-line shader and 158 small objects. Test: `Tape.BigMessageThenManySmallValues`.

## SpawnDev.SpawnJS 3.0.4 - 2026-10-15

### Fixed
- **A POCO with no parameterless constructor read back as an exception (or null through a worker).** `PocoReadPlan`
  built every object with `Activator.CreateInstance(type)`, so a positional record (`record Stats(float Fps, int Count)`)
  or a class whose get-only properties are set only by its constructor threw `MissingMethodException: Arg_NoDefCTor`.
  System.Text.Json - and so BlazorJS - builds them through their constructor; a BlazorJS app ported to SpawnJS lost
  them (AubsCraft's `RenderStats`, returned from its render-worker service, came back null and the map's stats line
  went blank). Now the same rule as System.Text.Json: no public parameterless constructor -> the
  `[JsonConstructor]` or the only public constructor; each parameter binds to the member of the same name (ignoring
  case) and is read under that member's JSON name (`[property: JsonPropertyName]` on a record parameter works); a null
  or absent member passes the parameter's default; settable members that are not parameters are set after
  construction. Tests: `PocoMarshaller.RecordRoundTrip`, `.RecordFromJavascriptObject`, `.GetOnlyConstructorClass`.
- **This fix was written on 2026-10-02 as 3.0.1-local.1, on the `v3` branch only, and never reached `main`**: 3.0.1,
  3.0.2 and 3.0.3 were released from `main` without it, so an app that moved from the `-local.1` build to a release
  (AubsCraft, 2026-10-14, to take SpawnDev.GameUI 1.1.0) lost it again and its stats line went blank. It is on `main`
  now (cherry-picked from 6a1a83a).

## SpawnDev.SpawnJS 3.0.3 / SpawnDev.SpawnJS.Blazor 3.0.4 - 2026-10-12

### Added
- **`HTMLTextAreaElement`** wrapper - it was missing entirely (Gemineachy needed it to drive a chat site's
  `<textarea>` compose box). `Value`, `DefaultValue`, `TextLength`, `Name`, `Placeholder`, `Rows`, `Cols`,
  `Wrap`, `Disabled`, `ReadOnly`, `Required`, `MinLength`, `MaxLength`, `Autocomplete`, `Form`, the selection
  members, `Select`, `SetSelectionRange`, both `SetRangeText` overloads and the constraint-validation members.

### Tests
- `FormElementTests` (new group): value round-trips exactly (newlines, `<tags>`, quotes, backslash, `$` patterns,
  emoji), attributes round-trip, selection + `SetRangeText` with `selectMode`, `Form` null when detached.
  Red-checked: a misspelled property name fails the round-trip case. Full suite 277/277.

### Fixed
- **`GPUVertexFormat.UInt16x4`** was named `nt16x4` (a truncated `UInt16x4`). It always serialized correctly
  (`"uint16x4"`); only the C# name was wrong. Code that used `nt16x4` must use `UInt16x4`.

### Release
- `SpawnDev.SpawnJS.Blazor` 3.0.4 has no change of its own; it is rebuilt so Blazor apps get the 3.0.3 core.
- Release gate: full suite 277/277 (SpawnJS.TestRunner, Release).

## SpawnDev.SpawnJS 3.0.2 / SpawnDev.SpawnJS.Blazor 3.0.3 - 2026-10-06

### Fixed
- **`PointerEvent.Width` / `Height` are `double`** (were `int`). They are doubles in the DOM, in CSS px, and a touch
  contact is fractional: `int` read a 23.5 px contact as 23 (measured in the new test). Source-breaking for a caller
  that stored them in an `int`.

### Added
- **`DataTransfer.Types`** (`string[]`), the formats set in dragstart in order ("Files" when files are dragged).
  SpawnDev.SpawnJS.RazorRenderer builds Blazor's `DragEventArgs.DataTransfer.Types` from it.

### Tests
- `EventWrapperTests`: a real `PointerEvent` built with width 23.5 / height 7.25 reads both back exactly (failed with
  23 before the fix), and `DataTransfer.Types` lists `text/plain`, `text/uri-list` in the order they were set.
  Full suite 273/273.
- `SpawnDev.SpawnJS.Blazor` 3.0.3 has no change of its own; it is rebuilt so Blazor apps get the 3.0.2 core.

## SpawnDev.SpawnJS 3.0.1 / SpawnDev.SpawnJS.Blazor 3.0.2 - 2026-10-04

### Added
- **`ReadableStream.PipeThrough` takes `CompressionStream`, `DecompressionStream`, `TextDecoderStream` and
  `TextEncoderStream`**, each with and without `PipeThroughOptions`. Javascript's `pipeThrough()` takes any
  `{ writable, readable }` pair, and those four are pairs but not `TransformStream`s, while the wrapper only had the
  `TransformStream` overloads. So `blob.Stream().PipeThrough(new CompressionStream("gzip"))` did not compile, and a
  consumer had to view the codec's reference as a `TransformStream` to gzip a Blob (SpawnScene's compressed scene
  export).
- **`TextEncoderStream`** (`Encoding`, `Readable`, `Writable`), the streaming `TextEncoder`. `TextDecoderStream` was
  already wrapped.
- `SpawnDev.SpawnJS.Blazor` 3.0.2 has no change of its own; it is rebuilt so Blazor apps get the 3.0.1 core.

### Tests
- `StreamPipeThroughTests`: gzip round trip (and the output starts with the gzip magic), deflate-raw round trip through
  the `PipeThroughOptions` overloads, and UTF-8 text with non-ASCII characters through `TextDecoderStream` then
  `TextEncoderStream`. Each checks the bytes that come back.

## SpawnDev.SpawnJS.Blazor 3.0.1 - 2026-10-01

### Fixed
- **`ElementReference.As<T>()` threw `NullReferenceException` in published apps.** It read Blazor's internal
  `WebElementReferenceContext.JSRuntime` with `GetType().GetProperty("JSRuntime", NonPublic | Instance)!`, and in a
  published .NET 10 Blazor WebAssembly app that type reflected no properties at all (measured in
  SpawnDev.MultiMedia.Demo, also with `PublishTrimmed=false`), so the `PropertyInfo` was null and every call failed
  inside `GetRuntime()`. It now calls the getter through `[UnsafeAccessor]`, which needs no property metadata and
  whose target the trimmer keeps. `SpawnDev.SpawnJS` itself is unchanged (3.0.0).

### Tests
- `SpawnJS.TestRunner --blazor` publishes `SpawnDev.SpawnJS.Blazor.Demo` in Release and checks the Home page's
  `_div.As<HTMLDivElement>()` sets the div text, with no console errors. The live suite is not a Blazor app, so
  nothing covered this before.

## SpawnDev.SpawnJS 3.0.0 / SpawnDev.SpawnJS.Blazor 3.0.0 - 2026-09-30

**One crossing per call.** 2.x crossed the .NET/JS boundary once per value: each argument, each POCO member, each array
element, and each member of a result read back. 3.0 writes the whole call - arguments, POCOs, arrays, the method - into a
per-instance **call tape** of 8-byte cells in pinned .NET memory. Javascript reads it through heap views in ONE `JSImport`
and writes the result back by a schema in the same crossing. Design and measurements: [Docs/v3-design.md](Docs/v3-design.md),
[Docs/architecture.md](Docs/architecture.md).

**Upgrading: build clean.** If the browser reports `SpawnJSInterop.<name> must be a Function but was undefined` after a version change, the app is running the previous SpawnDev.SpawnJS assembly against the new Javascript module. Delete `bin` and `obj` and rebuild. Seen while testing this release: the WebAssembly SDK's incremental webcil step kept the old `SpawnDev.SpawnJS.wasm` although `bin` held the new DLL (the package DLL in the NuGet cache was older than the last build).

### Changed
- **Calls:** `Get` / `Set` / `Call` / `New` and their async forms are one crossing whatever the arguments - a
  `GPUBindGroupDescriptor` with 3 entries was 104, a 16-member POCO 55, an `int[1000]` 4,006. The public call surface is
  unchanged.
- **Results:** a POCO, array, list, dictionary, tuple or `byte[]` returned from Javascript is described by a `JSSchema`
  and written back in the same crossing (async ones through `resolveTape`). Built-in scalar returns are unchanged.
- **Callbacks (JS -> .NET):** the arguments are written by their schemas into a pinned inbound buffer before .NET is
  called, so a handler reads nothing back across the boundary. A `Func` return value still costs one call.
- **POCO shapes:** member names cross once per runtime (a `JSShape`), not with every object. `[JsonIgnore]`
  (`Always`, `WhenWritingNull`, `WhenWritingDefault`), `[JsonPropertyName]` and `[JsonInclude]` behave exactly as in 2.x,
  and members declared `object`, an interface or a base class are still written by what the value IS.
- **Multi-instance:** everything is per .NET instance (`instanceInfo` keyed by `dotnetId`); the only page global is
  the `SpawnJSInterop` class. Two runtimes in one page are tested (`SpawnJS.TestRunner --twin`).

### Added
- **Generated POCO codecs.** `SpawnDev.SpawnJS.Generators`, a Roslyn source generator shipped inside this package, writes
  a codec for each POCO an assembly sends or reads: members read and set directly (private and protected ones, `init`
  setters and `required` members through `[UnsafeAccessor]`), Json attributes resolved at compile time, nothing for the
  trimmer to remove. Found by use (the types passed to and read from SpawnJS, and everything reachable through their
  members) and by the new `[SpawnJSPoco]` attribute for types only the running code knows (held in an `object`, used
  only in `.razor` markup). A type it cannot mirror exactly keeps the reflection plan. `JSPocoCodecs.UseGenerated =
  false` switches every POCO back to reflection.
- `JSTape` / `JSTapeReader` / `JSShape` / `JSSchema` - the marshaller API (see [Writing marshallers](Docs/writing-marshallers.md)).

### Breaking - custom marshallers only
- The marshaller contract is `Write(JSTape, T)`, `Schema` and `Read(ref JSTapeReader)`. `NetToJS` is removed, and so are
  the `JSToNet(ref ...)` read overloads the schemas replaced. A marshaller that only overrides the scalar `JSToNet`
  overloads keeps working for reads. Nothing in the SpawnDev packages implements a marshaller.
- `Callback.HandleCallback` (protected, for `Callback` subclasses) takes the argument reader.
- Binary compatibility, checked: every reference that SpawnDev.SpawnJS.WebWorkers 2.1.19, .RazorRenderer 2.1.11,
  .RazorUI 2.1.9, .BrowserExtension 2.1.5, .Cryptography 2.0.2, .Blazor 2.1.19, SpawnDev.RTC, SpawnDev.WebTorrent,
  SpawnDev.MultiMedia, SpawnDev.AsyncFileSystem, SpawnDev.UnitTesting.Browser and SpawnDev.ILGPU 5.2.25 make into
  SpawnDev.SpawnJS resolves against 3.0.0 (0 missing), so they run on 3.0 without a rebuild.

### Fixed
- `IListMarshaller.CanMarshal` tested for the wrong type (it is not registered, so nothing reached it).

### Measured
Published Release, Chrome, us per call, 2.1.20 -> 3.0.0 (1 crossing each in 3.0): see the README's Performance
section. SpawnDev.ILGPU on WebGPU: `createBindGroup` 202 -> 38 us, an unbatched dispatch 251 -> 80 us host time.

### Tests
Live suite 268 cases (was 229), all passing untrimmed and trimmed, with generated codecs and with `?nocodecs`
(`SpawnJS.TestRunner --nocodecs`); `Codec.Parity.*` compare every generated codec with the reflection plan. Twin
(two runtimes, one page) 12/12.

## SpawnDev.SpawnJS 2.1.20 - 2026-09-30

### Fixed
- **Disposing a Callback never released its Javascript function.** `Callback.Dispose` asked Javascript to release
  `${dotnetId}_${callbackId}` using `SpawnJSRuntime.Instance.Id` - the globalThis sentinel (-1) - instead of the
  runtime's `DotnetInstance.Id`, which the function was registered under, so the key never matched. Every Callback
  ever sent stayed in `SpawnJSInterop._callbacks` for the life of the page (a disposed one was still callable from
  Javascript; .Net just ignored it). Test `CallbackMarshaller.DisposeReleasesTheJavascriptFunction` fails before the
  fix (1 function left after Dispose) and passes after.
- **A POCO member declared as a custom interface or an abstract class could not be marshalled.** `IShape Shape`
  holding a `Circle`, or `Animal Pet` holding a `Dog`, threw `GetMarshaller failed: IShape` before JavaScript ran.
  `PocoMarshaller` used the member's DECLARED type whenever it was an interface or abstract (added in 2.1.19 for
  collection expressions), and only `IEnumerable<>` has a marshaller for that. Members are written by the VALUE's
  runtime type again; the 2.1.19 collection-expression case (`Filters = [filter]`, a compiler-synthesized list) is
  handled by `IEnumerableMarshaller`'s concrete-collection writer, which is what actually fixed it.
- **WebGPU optional enum members crossed as `null` or as numbers.** `GPUCopyExternalImageDestInfo.ColorSpace`
  (`PredefinedColorSpace?`, no WhenWritingNull) sent `colorSpace: null`, so EVERY `copyExternalImageToTexture` threw
  "not a valid enum value of type PredefinedColorSpace"; when set it crossed as a NUMBER (bare enums marshal as
  numbers). Now `EnumString<PredefinedColorSpace>?`, omitted when unset. `GPUExternalTextureDescriptor.ColorSpace` was
  a public FIELD (never marshalled) - now an omitted-when-unset `EnumString` property. `GPUSamplerBindingLayout.Type`
  (spec default "filtering") is omitted when unset instead of sent as null.
- **A POCO passed where its BASE type is declared lost its derived members.** Typed calls marshal by the declared
  parameter type, so `SubtleCrypto.DeriveKey(KeyDeriveParams algorithm, ...)` given a `Pbkdf2Params` wrote only
  `{ name }` and `deriveKey` threw `Pbkdf2Params: salt: Missing required property` - every PBKDF2 key derivation (and
  `SpawnDev.SpawnJS.Cryptography`'s `GenerateAESGCMKey`) failed. `PocoMarshaller` now walks the VALUE's type when it is
  a subclass of the declared one. BlazorJS never hit this (it passed `params object[]`).
- `GPUCopyExternalImageSourceInfo.Flip` crossed to JavaScript as `flip`, which is not a WebGPU member, so
  `copyExternalImageToTexture` silently ignored it and never flipped. Added `FlipY` (the spec name); `Flip` is now an
  `[Obsolete]` alias that forwards to `FlipY` and is not serialized. Same fix in SpawnDev.BlazorJS.

### Tests
- 16 `RuntimeTyped.*` cases: members declared `object` (int, string, bool, POCO, array, live JS object), mixed
  `object[]`, `IEnumerable<int>` and `IEnumerable<POCO>` from single and multi element collection expressions,
  `IList<object>`, a custom interface, an abstract base, and top-level `object` values. Checked through a new
  `SpawnJSTests.shape()` fixture helper (a deep, typed picture of what JavaScript received). Red-checked: the old
  `PocoMarshaller` fails the interface and abstract cases with the exact error; restoring the pre-2.1.19
  `IEnumerableMarshaller` cast fails the four collection-expression cases with `InvalidCastException` (2.1.19 had
  shipped with no test). Full suite 228/228.
- `PocoMarshaller.WebGPUOptionalEnumMembersOmittedWhenUnset` (red-checked: fails "unset colorSpace was written").
- `PocoMarshaller.DerivedValueThroughBaseDeclaredType` + `PocoMarshaller.SubtleCryptoDeriveKeyPbkdf2` (a real
  PBKDF2 -> AES-GCM deriveKey). Red-checked against the old marshaller: both fail with the exact browser error.
  Full suite 211/211.
- `PocoMarshaller.UnionMemberHoldingByteArray`.
- `PocoMarshaller.GPUCopyExternalImageSourceInfo.FlipY`: asserts the JS object carries `flipY` and no `flip`, for both
  `FlipY` and the obsolete `Flip`. Red-checked: forcing the old `flip` wire name fails it.

## SpawnDev.SpawnJS 2.1.18 - 2026-09-23

### Fixed

- **A rejected async call lost the JS error's NAME.** Every awaited `CallAsync` / `GetAsync` / async
  method that rejected surfaced as a plain `System.Exception` carrying only `error.message`: a
  DOMException's name - the part that says WHY (`NotFoundError`, `NotAllowedError`, `NotReadableError`,
  `AbortError` ...) - was dropped, and an `OverconstrainedError` (what `getUserMedia` raises for an
  unsatisfiable exact constraint), whose message is usually EMPTY, arrived as a blank exception. Found by
  SpawnDev.MultiMedia, which could not tell a missing camera from a denied one. It now throws
  `JSException` with `Name` set; `Message` is unchanged (still just the message), and an
  OverconstrainedError's message names its constraint. `JSException` derives from `Exception`, so every
  existing `catch` keeps working.
- **A rejected Promise read as a `Task` had the same loss.** `TaskMarshaller` flattened the rejection
  reason to a string, so the name survived only as text inside the message ("NotFoundError: ...").
  It now converts the reason exactly like `Promise`'s own rejection path and throws `JSException` with
  `Name`.
- `FileSystemHandle.IsSameEntry` returned a Promise marshalled as a bool; it now awaits it (and the
  suite is reachable again from `?tests=`, so its guards are verified).

### Added

- `AudioScheduledSourceNode.Start(double)` / `Stop(double)` overloads: a float-cast `CurrentTime` could
  schedule a stop in the past and leave an oscillator running forever.

### Tests

- `TaskMarshaller.InRejectedWithDOMException_KeepsName`, `..._InRejectedWithOverconstrained_KeepsNameAndConstraint`,
  `..._InPromiseAsTaskRejectedWithDOMException_KeepsName`. Red-checked: with the old JS error conversion
  the two async-call cases fail; the Task case failed before the TaskMarshaller change. Full suite
  207/207.

## SpawnDev.SpawnJS.Blazor 2.1.18 - 2026-09-16

### Fixed

- **`ElementReference.As<T>()` returned `null!` when it could not resolve, and said nothing.** A method
  whose signature promises `T` handing back a null-forgiving null means every caller dereferences it and
  gets a bare `NullReferenceException` - "Arg_NullReferenceException", no frame, no cause, nothing naming
  the method at all.

  It resolves through `ElementReference.Context`, recognising only Blazor's `WebElementReferenceContext`.
  MEASURED 2026-09-16: an app hosted by `SpawnDomRenderer` called it, got null every time, and the symptom
  - a chat transcript that would not scroll - was blamed in turn on flex layout, on scroll-anchoring logic
  and on image load order, through three rounds of fixes to a method that had never once run.

  It now throws an `InvalidOperationException` naming the cause and the fix. ⚠️ Nothing that WORKED
  changes: a caller that got a usable element still gets one.

### Added

- **`ElementRef<T>` - a typed `@ref` target.** Write `@ref="_canvas"` against an
  `ElementRef<HTMLCanvasElement>` field and ask it for the element: `using var canvas = _canvas.Get();`.

  🔴 **Why a holder rather than implicit operators on the wrappers.** A user-defined conversion must be
  declared in the source type or the destination type. The source is Microsoft's `ElementReference`; the
  destinations live in `SpawnDev.SpawnJS`, which deliberately does not reference
  `Microsoft.AspNetCore.Components` and cannot name `ElementReference` at all. Per-type operators would
  push a Blazor dependency into the dependency-free core. This package already references Components, so
  one generic type here covers every wrapper.

  ⭐ **It resolves lazily.** Converting at capture time would allocate a live JS slot per capture, and
  `@ref` re-captures on re-render - SpawnJS slots are manual, nothing collects them, and the `@ref` syntax
  gives a component nowhere to dispose the previous value. This stores only the reference (a free struct)
  and hands out a wrapper for the caller to `using`.

  ⚠️ `Get()` returns null when not yet captured, which is ordinary. A captured reference that cannot be
  resolved throws instead - that is a misconfiguration, and returning null for it is what cost the
  afternoon above.

  ⚠️ `SpawnDev.SpawnJS.RazorRenderer` ships its own `ElementRef<T>` for `SpawnDomRenderer` hosts. Different
  namespaces, and a project has one renderer, so they never meet.

## [2.1.10] - 2026-09-02

### Fixed

- **The callback shim released the args slot on the straight line, not in a `finally` - so a throwing
  handler stranded the slot AND left a `once` callback able to fire again.** The JS shim held the args
  array, called into .NET, then released it:

  ```js
  var argsId = SpawnJSInterop.spawnJSObjectHold(args);
  handleCallback(callbackId, argsId, argsCnt);
  SpawnJSInterop.spawnJSObjectRelease(argsId);
  if (once) delete SpawnJSInterop._callbacks[callbackIdPair];
  ```

  .NET deliberately does not release that slot itself - doing so would cost an extra crossing per
  callback, and `Callback.HandleCallback` documents it (`FromID` with `preventDispose: true`). So the
  release above is the ONLY one.

  An exception from the user's handler propagates out of `HandleCallback` and back into JS here. ⚠️ This
  is NOT the runtime-killing case - the JS caller is usually a browser event dispatcher, which logs an
  uncaught error and carries on. The page survives and **both** cleanup lines are silently skipped, so the
  args array is stranded in `spawnJSObjects` for the life of the page, and a `once` callback stays
  registered JS-side and **can fire again**. The second of those is a correctness bug, not merely a leak.

  Both now run in a `finally`.

  MEASURED: a mid-run dump of `SpawnJSInterop.spawnJSObjects` from a consuming app showed ~30 stranded
  empty arrays - the exact shape of a zero-argument callback's args. After the fix the table holds 2
  arrays at rest and returns to 2 after a forced GC following repeated runs; they no longer accumulate.
  ⚠️ That is an after-the-fact comparison against the reported symptom, not a controlled A/B.

## [2.1.9] - 2026-08-28

### Fixed

- **The app-root resolver matched the framework folder BY NAME, so a renamed framework folder resolved
  `AppBaseUri` one level too deep** (`wwwroot/SpawnDev.SpawnJS.lib.module.js`).
  `SpawnJSInterop.#appRootFromLoadUrl` normalizes whatever URL a runtime artifact was loaded from back to
  the app root, and it did that by stripping a literal trailing `_framework/`. A published app can rename
  that folder - `SpawnDev.SpawnJS.WebWorkers`' `SpawnJSWebWorkersFrameworkFolderName` does exactly that,
  because a browser extension may not have a root folder whose name starts with `_`. The name match then
  failed silently and `AppBaseUri` came back as the framework folder ITSELF. Every URL built on it
  resolved one level too deep; worker entrypoints 404'd at `<root>/framework/main.classic.js`, which
  presents as a crashed renderer rather than a clean error.

  The folder is now identified by WHAT was loaded, never by what it is NAMED: the runtime entry
  (`dotnet.js` / `dotnet.<fingerprint>.js` / `dotnet.native.worker.<fingerprint>.mjs`) and every
  boot-manifest resource (`.wasm`/`.dll` assemblies, ICU `.dat`/`.blat`, `.pdb` symbols) live in the
  framework folder, so the app root is that folder's parent; anything else - a bundled entrypoint such as
  `main.classic.js` / `main.module.js` - already sits AT the app root and is not walked up. Behaviour for
  a normal `_framework` publish is unchanged.

### Added

- **`SpawnJSInterop.appRootFromLoadUrl(url)`** - the app-root normalizer, exposed so it is diagnosable and
  directly testable. 14 new `AppRoot.*` tests in the Demo suite drive that production function over every
  shape the resolver is handed (fingerprinted and unfingerprinted runtime entry, boot resources, a
  sub-path app, a RENAMED framework folder, a bundled entrypoint at the app root, query/fragment, and the
  rejected blob/empty/null inputs), plus a live `AppBaseUri` check in the running app.

## [2.1.7] - 2026-08-18

### Fixed

- **`HeapView`'s `ReadOnlyMemory<T>` constructor was dead** (`JSObjects/HeapView.cs`). It sized the
  view from `_memorySource` - the field only the `Memory<T>` constructor sets - so every call threw
  `InvalidOperationException: InvalidOperation_NoValue` before the view was ever created. That killed
  `HeapView.Create(ReadOnlyMemory<T>)`, `HeapView.CreateCopy(ReadOnlyMemory<T>)` and everything built
  on them; in SpawnDev.WebTorrent it took out every browser OPFS piece write
  (`OpfsChunkStore.PutAsync`). A `T[]` argument binds to the `Memory<T>` overload, so the whole
  library and its test suite went through the working lane and nothing noticed.

- **Disposing a `HeapView` whose constructor threw no longer takes down the runtime.** `Dispose(bool)`
  dereferenced `View`, which is null on an instance whose constructor threw before assigning it. The
  instance is still finalized, and an exception escaping a finalizer is fatal on the .NET WASM
  runtime: it exits with 255 and every later interop call fails with `Assert failed: .NET runtime
  already exited with 255`. So one broken constructor turned into an unrecoverable page. `View` is now
  null-checked, and the finalizer swallows anything that still escapes.

  The dispose flag was also inverted (`_disposeView = true` -> `_viewTaken`) so the safe behaviour is
  the field's DEFAULT value. Field initializers do not run when a constructor throws, so a flag that
  needed its initializer to be correct was wrong on exactly the instances that matter.

- **The non-generic `HeapView.CreateCopy(...)` overloads gave away a view they still owned.** All 22
  of them (11 `ReadOnlyMemory<T>`, 11 `Memory<T>`) were written as `=> Create<T, TView>(source, true)`
  and relied on the implicit `HeapView<T,TView>` -> `TView` conversion to produce the return value.
  That hands the caller the view while leaving the `HeapView` itself un-taken, undisposed and NOT
  finalization-suppressed - so when the temporary was collected its finalizer ran
  `View.Dispose()` and released the slot the caller was still using. They now route through
  `CreateCopy<T, TView>(source)`, which calls `TakeViewAndDispose()` - the same path the generic
  overload already used.

  Symptom in SpawnDev.WebTorrent: `AsyncFSChunkStore.PutAsync` builds the view, `await`s, then writes
  it, and the write failed with `Failed to execute 'write' on 'FileSystemWritableFileStream': The
  provided value is not of type 'WriteParams'` - JS receiving a released slot. Note this could not be
  reproduced from a synchronous test: in single-threaded WASM finalizers run when control yields to
  the JS event loop, not inside a synchronous `GC.Collect()` / `GC.WaitForPendingFinalizers()`.

### Added

- **9 `HeapView` tests** in the Demo suite (`UnitTests/MarshallerTests.cs`): six covering the
  `ReadOnlyMemory<T>` lane end to end (live view geometry, later .NET writes seen through a live view,
  multi-byte element sizing, copy independence, `CreateCopy`, empty source) and two covering disposal
  of a view whose constructor threw. All six `ReadOnlyMemory` tests fail against the previous code
  with the production exception, and the dispose test fails with the production
  `NullReferenceException`.

## [2.1.6] - 2026-08-18

### Added

- **`JsonElement` marshalling** (`Marshallers/JsonElementMarshaller.cs`, registered in
  `SpawnJSRuntime`). A `JsonElement` now crosses as a REAL Javascript value - an object becomes a JS
  object with live members, an array a JS Array, a primitive a JS primitive - rather than as a string
  containing JSON. Both directions move raw JSON text and let the other side parse it, using
  `JsonElement.GetRawText()` and `JsonDocument.Parse`, so nothing is serialized twice and the
  marshaller carries no reflection-based `System.Text.Json` dependency (no `IL2026`, and it works in
  an app built with `JsonSerializer.IsReflectionEnabledByDefault=false` - which the Blazor WASM SDK
  sets by default, and where the reflection-based serializer throws at runtime).

  A JS `undefined` reads back as `JsonValueKind.Undefined` and a JS `null` as `JsonValueKind.Null`;
  the two stay distinguishable, which is why there is no nullable companion marshaller -
  `JsonElement` models absence itself. `default(JsonElement)` writes JS `undefined`, so that round
  trips too.

- **`SpawnJSObjectReference.PropertySetRawJson(key, json)`** - writes pre-serialized JSON text
  straight through to the JS side's `JSON.parse`. `PropertySetJson` takes an `object` and runs the
  serializer on it, so handing it text that was already JSON encoded it a second time and landed a
  STRING on the JS side instead of an object. The raw form is what a caller holding JSON text wants,
  and it drops the reflection dependency with it.

- **16 `JsonElementMarshaller` tests** in the Demo suite (`UnitTests/MarshallerTests.cs`), covering
  both directions, both the int-key (call argument) and string-key (named member) write paths, the
  null/undefined distinction, nesting, and non-ASCII with JSON escapes. Suite is **176/176**.

### Fixed

- **`RTCStatsReport.Entries` / `Keys()` / `Values()` always came back EMPTY**
  (`JSObjects/WebRTC/RTCStatsReport.cs`). All three JS methods return a **Map Iterator**, not an
  Array, but the wrappers asked for `T[]` and so went through `ArrayMarshaller`, whose `JSToNet`
  sizes the result from `value.length`. An iterator has no `length`, so the read produced 0 and
  every caller got a zero-length array back - silently, with no error to explain it. `RTCStatsReport`
  was the only Map-like wrapper in the library still doing this; `Map`, `Set`, `Headers`,
  `URLSearchParams`, `DOMTokenList` and `TypedArray` all already declare these members as
  `Iterator<T>`. The three members now do the same and materialize via `Iterator<T>.ToArray()`
  inside `Using(...)` so the iterator's JS slot is released.

  Downstream: this is what made `SpawnDev.RTC`'s `IRTCStatsReport.Entries()` return nothing on the
  browser backend, so `getStats()` reported no candidate-pair and no peer-connection entry no matter
  how healthy the connection was.

## [2.1.5] - 2026-08-17

### Fixed

- **`HeapView.Dispose()` freed NOTHING** (`JSObjects/HeapView.cs`). The public `Dispose()` set
  `IsDisposed = true` *before* calling `Dispose(true)`, whose first statement is `if (IsDisposed) return;` -
  so the guard short-circuited the real work every time. Neither `ReleaseHandle()` nor `View.Dispose()`
  ever ran on the dispose path. Consequences: (1) the backing `TypedArray` view kept its JS slot held,
  released only if/when its own finalizer eventually ran, and (2) on the zero-copy path (`copy: false`)
  the pinned `MemoryHandle` / `GCHandle` stayed **pinned for the life of the app** - a managed-heap leak,
  not just a JS-slot one. `Dispose(bool)` now owns the flag. Every `using var heapView = ...` in the
  library (`TypedArray.Read`/`Write`/`Set`/`ReadBytes`, all 12+ call sites) was silently leaking.
- **`PocoMarshaller` / `DictionaryMarshaller` leaked one JS slot per marshalled argument.**
  `WriteToNewObject()` allocates a JS object via `JS.New<SpawnJSObjectReference>("Object")` - a strong
  slot-table entry with manual lifetime - and both `NetToJS` overloads did
  `jsParent.Set(jsKey, WriteToNewObject(value))`, dropping the returned handle on the floor. `Set` performs
  a real JS reference assignment (`parent[prop] = value`), so the temporary's slot is safe to release
  immediately; nothing did. Every sibling marshaller (`Array`, `IList`, `List`, `IEnumerable`, `ITuple`)
  already had this right via `using var outArray = JS.NewJSArray()`; these two were the outliers.
  Impact scaled with call rate: a WebGPU dispatch loop marshals a `GPUBindGroupDescriptor` **per dispatch**,
  so the slot table climbed into the tens of thousands and outran the WASM GC, ending in OOM. Measured on
  the SpawnDev.ILGPU demo suite: 544 undisposed references from a single dispatch call site over ~90s,
  reduced to zero.

## [1.1.9] - 2026-08-07

### Added

- **Trusted Types wrappers** (`JSObjects/TrustedTypes/`): `TrustedTypePolicyFactory` (`window.trustedTypes`),
  `TrustedTypePolicy`, `TrustedHTML`, `TrustedScript`, `TrustedScriptURL`, and `TrustedTypePolicyOptions`.
  These let code create a Trusted Type policy and produce approved values on a page whose CSP enforces
  `require-trusted-types-for 'script'` (e.g. YouTube, Gmail), where a plain string is refused at an
  injection sink. `CreatePolicy` takes `Callback`s (not `new Function`, which such a page's `unsafe-eval`
  block would also refuse) and builds the policy-options record explicitly so the JS keys are exact.
- **`DOMParser.ParseFromString(TrustedHTML, mimeType)`** overload - `parseFromString` is a Trusted Types
  sink and throws `This document requires 'TrustedHTML'` for a plain string under enforcement, so callers
  that may run on such a page pass a `TrustedHTML` produced by a policy. Kept in sync with the same addition
  in SpawnDev.BlazorJS.

## [1.1.4] - 2026-08-05

### Added

- **`SpawnJSRuntime.AppBaseUri`** - the URL the app was loaded from (its own `main.*` / `_framework`
  origin), with a trailing slash. Unlike `document.baseURI` (the host page's base), this stays correct
  when the app is served from a CDN at a different path than the page, which is what worker entry scripts
  must resolve against. Determined per-runtime from this app's own dotnet runtime
  (`Module.mainScriptUrlOrBlob`, measured in both window and worker scopes; `getConfig().resources`
  resolvedUrl as backup), so two SpawnJS apps loaded from different origins on one page each report their
  own base - no `globalThis`, no page coupling. `AppBaseUriSource()` reports which shape resolved it,
  mirroring `WasmMemoryBufferSource()`. Guards: `AppBaseUriTests`.

## [1.1.2] - 2026-08-04

### Fixed

- **`DOMParser.ParseFromString`** was passing the input HTML string *as the method name*
  (`JSRef.Call<Document>(input, mimeType)` instead of `JSRef.Call<Document>("parseFromString", input, mimeType)`),
  so every call threw `TypeError: target[name] is not a function` at runtime while compiling clean. Added a
  `PortedDOMParserParseFromStringTest` regression guard.

### Changed

- Restored the test harness build: `ArgumentFrameTransportTests` needed `using SpawnDev.SpawnJS.Native`
  and `JSInteropTestsCore` needed `Reflect` qualified to `Native.Reflect` after the `Native.Reflect`
  namespace correction and the addition of `JSObjects.Reflect`.

## [1.1.0] - 2026-07-31

### Added

- **Fleshed-out `Window` wrapper.** Timers (`SetTimeout`/`SetInterval`/`ClearTimeout`/`ClearInterval`),
  `RequestAnimationFrame`/`CancelAnimationFrame` and `RequestIdleCallback`/`CancelIdleCallback` (each with
  `Callback`, `Action`, and `Func<Task>` overloads), `Fetch`, `CreateImageBitmap`, the File System Access
  pickers (`ShowOpenFilePicker`/`ShowSaveFilePicker`/`ShowDirectoryPicker` with support probes),
  `GetComputedStyle`, `MatchMedia`, `GetSelection`, `GetScreenDetails`, `Open`/`Close`/`Focus`/`Print`/
  `Stop`, `Alert`/`Confirm`/`Prompt`, `PostMessage`, `QueueMicrotask`, and the window geometry methods
  (`ResizeBy`/`ResizeTo`/`MoveBy`/`MoveTo`/`Scroll`/`ScrollBy`/`ScrollTo`).
- **`SpawnJSRuntime.Fetch(...)`** convenience overloads on the global scope, and `IGlobalScopeSource`.
- **`Toolbox.Async`** helper (`Run`/`RunAsync`) for firing async lambdas without a captured `async void`.
- **Parameterless `AddSpawnJSRuntime()`** extension overload.

### Fixed

- **Marshalling a Javascript array into `Array<T>` threw `MissingConstructor_Name`.** The generic
  `Array<TArrayItem>` deserialization constructor took `IJSInProcessObjectReference` (a leftover from the
  BlazorJS wrappers). `SpawnJSObjectReference` only *implicitly converts* to that interface, and
  `Activator.CreateInstance(type, new SpawnJSObjectReference(...))` - the path every wrapper is built
  through in `SpawnJSObjectMarshaller.JSToNet` - does not consider user-defined implicit conversions, so
  it could not bind the constructor and threw
  `MissingMethodException: MissingConstructor_Name, SpawnDev.SpawnJS.JSObjects.Array\`1[[...]]` on the
  first read of any JS array into `Array<T>`. It now takes `SpawnJSObjectReference`, matching the
  non-generic `Array` and every other wrapper.
- **Reading a Javascript number into a `Nullable<T>` over the frame path threw instead of returning the
  value.** `ReadFrameResult`'s primitive fast-path selected on the declared type without unwrapping
  `Nullable<T>`, so `Get<int?>` matched none of `double`/`int`/`float`/`long`/`bool` and fell through to a
  marshaller handle built over the scratch buffer at the call's own offset - where the call's first
  argument still sat. `JS.Get<int?>("navigator.hardwareConcurrency")` failed with
  `Value is not a Number: [object Window]` while `Get<int>` worked. The fast-path now selects on the
  underlying type, and the same-offset fallthrough stores the primitive payload into the scratch slot
  first, so any numeric type the fast-path does not name (`short`, `byte`, `Half`, a numeric enum) reads
  the returned value rather than the argument. Regression guards: `NullableNumberFromDottedPathTest`,
  `NonFastNumericFromDottedPathTest`.

## [1.0.0] - 2026-07-21

First release. SpawnJS is Javascript interop for .Net WebAssembly that does not serialise: references
are held as integer slots rather than `JSObject` proxies, and outbound call arguments are written into
.Net's own memory that Javascript views directly, so a call carries only a command name, an offset and
a length.

### Removed

- The argument-transport experiments the shipped frame beat, so 1.0.0 exposes only the winner:
  `HeapArgBuffer` (structure-of-arrays) and `HeapArgFrame3` (stride-24 string frame);
  `HeapArgFrame.WriteTaggedByte` / `ReadTagByte` (a byte tag, beaten by an f64 tag in the slot's
  padding); and the `SpawnJSRuntime.UseArgFrame` switch with the old Javascript-side argument array it
  selected. The probe surface these left behind goes with them - `SlotInterop.BindArgBuffer`,
  `HeapSum`, `HeapTaggedSum`, `FrameTaggedSum`, `FrameStringLength`, `SlotStringLength`, `SlotSum` and
  their Javascript counterparts. `SlotInterop` stays public with the production-shape probes.
- `__sjsBuildObject` and `SlotInterop.BuildObject`. Building a value into a slot and handing the slot
  back leaks by construction; it is deleted rather than left as a trap. `__sjsBuildObjectInto`, which
  assigns without allocating a temporary, stays.

### Fixed

- **Two slot-table leaks, both found only under a real WebGPU dispatch.** Replacing the `JSObject`
  proxy with slot ids moved lifetime from the runtime's GC to the library: `__sjsSlots[n]` is a strong
  reference nothing collects, so a slot owned by nobody leaks the entry and the Javascript value it
  names. WebAssembly's GC is too lazy for finalizers to cover it.
  - An object passed as a call **argument** was built into a slot whose id was handed over, and nothing
    freed it - two entries per GPU dispatch, 4495 live slots after 2000 launches. Object arguments are
    now carried as `ArgTag.InlineObject`: the payload packs the member region's own absolute heap index
    and pair count, so Javascript builds the object in place while reading the argument list. No slot,
    nothing to free, still one crossing, and nesting composes through the same path.
  - **Interning treated every string as a repeated literal.** A string that never recurs took a slot
    nothing would read again. `Callback` names itself `cb_{n}`, unique per instance, twice per awaited
    promise: 402 dead slots over 200 awaits. A string is now interned on its **second** sighting.

### Added

- `ArgTag.InlineObject` and `ArgTag.PackInline`, with the matching `SJS_TAG_OBJECT` on the Javascript
  side.
- A numeric inbound callback path - `registerCallbackById` / `registerCallbackVoidById`,
  `_JSToNetCallById`, and the `_jsToNetById` table - so an anonymous callback's generated id crosses as
  a number instead of a marshalled string on every invocation. Named handlers keep their string key,
  which is public API.
- `SlotInterop.SlotTableCount()` - the size of the actual slot table. `SpawnJSHandle.LiveSlotCount`
  counts only handle-owned slots and read zero through both leaks above, so a guard needed something
  that can observe the failure.
- `ArgumentSlotLeakTests` - asserts the slot table does not grow across repeated calls that pass
  objects, nested objects and unique strings, and that a repeated string still interns exactly once.
  Both leak guards were verified to fail against the reintroduced bugs.

### Performance

Measured on a real GPU adapter (NVIDIA Lovelace, `fallback=False`), SpawnDev.ILGPU WebGPU dispatch:

| | before | after |
|---|---:|---:|
| kernel launch (queue only) | 207.2 us | **154.4 us** |
| dispatch + `SynchronizeAsync` | 695.4 us | 782.8 us |

The launch path is 25% cheaper and the slot table no longer grows. The synchronising round trip is
still slower than the pre-transport baseline - see Known issues.

### Known issues

- **Dispatch + `SynchronizeAsync` is ~12% slower than baseline (780us vs 695us) and the cause is not
  yet known.** The callback id was the stated suspect and has been **ruled out by measurement**: making
  anonymous callbacks numeric end to end left the figure unchanged (780 +/-24 against 783 +/-17). Both
  slot leaks are fixed and the table no longer grows, so it is not accumulation either. Next candidates
  are the promise-to-task conversion itself (two `Callback`s plus a `CallbackGroup` per await) and the
  `Promise.ThenCatch` round trip - neither measured yet.

## Earlier work

The transport this changelog starts from - slot-native reads with no `JSObject` proxy outside startup,
the argument frame in .Net memory read through the runtime's own `HEAPF64`/`HEAPU8` views, one-crossing
descriptor marshalling, typed inbound invocation, and instance-scoped per-runtime state - landed before
this file existed. See the git history from `b231f76` onward.
