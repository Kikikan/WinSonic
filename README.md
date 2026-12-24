# WinSonic

A modern music streaming client for Windows, compatible with the Subsonic API and built with WinUI3. Enjoy and manage your music collection from your Subsonic server seamlessly on your desktop.

---

## 🚀 Features

* **Subsonic API Compatibility**: Stream music from any Subsonic-compatible server.
* **WinUI3 Interface**: Crisp, native Windows 11 look-and-feel with Fluent design.
* **Home**: The player next to your recently played, recently added, most played, highest rated and random albums. It turns into the player bar when you open another page.
* **Mixes**: Play random songs from your whole library, random albums from start to finish, or music from a decade.
* **Playlists & Queue Management**: Listen to playlists and queue tracks on the fly.
* **Remembers the Queue**: The queue and your place in it are back after a restart. If your server supports it, you can also continue on another device, or pick up here what you played there.
* **Synced Lyrics**: Lyrics follow the song, word by word if the server supports it. Click a line to play from there.
* **Related Music**: Find songs similar to the playing one, and the artist's top songs. What shows up depends on your server; many need Last.fm set up.
* **Streaming Quality**: Choose a quality per server to use less data: the server converts larger songs while streaming (Opus or MP3).
* **Offline Downloads**: Keep songs, albums and playlists on your device and play them without the server. Downloads have their own quality setting, and the server does the converting.
* **Cache**: Songs you play stay on your device, up to a size you choose (1 GB by default), so playing them again uses no data.
* **Internet Radio**: Play the stations your server lists, with the current track's title, and manage them.
* **Sharing**: Create public links to songs, albums and the songs of a playlist, and manage them. Needs a server that supports sharing and lets your account use it.
* **ReplayGain**: Evens out how loud songs are, by track, by album, or whichever fits the queue. Quiet songs are boosted without distortion. Needs a server that sends ReplayGain values. Off by default.
* **Gapless Playback**: Experience uninterrupted listening between tracks.
* **Media Controls**: System media transport controls, global hotkeys, and taskbar integration.
* **Themes**: Light and dark themes based on system preference.

---

## 🎨 Screenshots

### Add new server connection
![image](https://github.com/user-attachments/assets/d9f52357-8f03-427a-9ea7-0a059150081e)

### Albums view
![image](https://github.com/user-attachments/assets/03f9d11b-c2a5-4fb6-92b3-83becdd380a3)

### Songs view
![image](https://github.com/user-attachments/assets/5f80ebe0-8084-4c12-942d-aaf839f04e8c)

### Now playing queue
![image](https://github.com/user-attachments/assets/c38a2c68-765d-4c56-83c5-3c4e47a0c007)

---

## 📋 Requirements

* **Windows 10 or 11**
* **.NET 11 Desktop Runtime**
* **Access to a Subsonic-compatible server**

---

## 💾 Installation

1. Download the latest release from the [Releases](https://github.com/Kikikan/WinSonic/releases).
2. Extract the appropriate `.zip` archive for your architecture (WinSonic_x.y.z.w_ARM64.zip or WinSonic_x.y.z.w_x64.zip).
3. Inside the extracted folder, right-click `Install.ps1` and select Run with PowerShell to install the app.
  - If not working, use these PowerShell commands:
    - `Import-Certificate -FilePath .\WinSonic_x.y.z.w_arc.cer -CertStoreLocation Cert:\LocalMachine\TrustedPeople`
    - `Add-AppPackage .\WinSonic_x.y.z.w_arc.msix -DependencyPath .\Dependencies\arc\Microsoft.WindowsAppRuntime.1.7.msix`
4. Follow any prompts to allow the script to run and confirm certificate installation.
5. Launch WinSonic from the Start menu.

Alternatively, clone and build from source. Use Visual Studio for development.

---

## ▶️ Usage

1. **Server Management**:
   * Go to **Servers** → **Add**. Enter your Subsonic server URL, username, and password. For servers with API keys (the OpenSubsonic `apiKeyAuthentication` extension), choose **API key** under **Sign in with** and paste a key created on the server instead.
   * Use **Servers** → **Edit** to manage added servers.
   * To use less bandwidth, choose **High**, **Medium** or **Low** (320, 192 or 128 kbps) for a server in **Settings** → **Playback**. The default, **Original**, streams your files unchanged.
3. **Browse Library**:
   * Navigate your music by Albums, Artists, or Genres.
   * Organize and modify your favorite songs.
   * Rate songs and albums from one to five stars: use the stars in the right-click menu, on an album's page or on the **Now Playing** page. In a song table, you can also point at a row and click a star. Click the current rating again to remove it. The **Albums** page can list the highest rated first, and the **Home** page shows your highest rated albums. Song tables also show the average rating of all users if your server sends it.
5. **Play Music**:
   * Double-click on the track or right-click, then use the ▶️ button to start playback.
   * Create a music queue on the fly; insert the next song or append it to the end of the queue.
   * On the **Radio** page, double-click a station to play it. The queue is kept: stop the radio to return to it. Adding, editing and deleting stations is hidden if the server says your account is not an administrator.
   * To share a song or an album, right-click it and choose **Share…**. The link is copied, and anyone who has it can listen, without an account. On a playlist's page, **Share Current Songs…** does this for the songs in it; the link doesn't follow later changes to the playlist. See, change and delete your links on the **Shares** page.
   * WinSonic starts with the queue you last used, paused. If another app saved a newer one on your server, it starts with that one. A queue with songs from several servers is only remembered on this device.
   * To view the **Now Playing** queue, click on the currently playing song next to the media controls.

### Adding ReplayGain values

ReplayGain (**Settings** → **Playback**) only changes songs that have ReplayGain values. These are [tags in your music files](https://en.wikipedia.org/wiki/ReplayGain#Metadata), which your server passes on to WinSonic. If songs have none:

1. Add them to your music files with a tool such as [rsgain](https://github.com/complexlogic/rsgain) or [foobar2000](https://www.foobar2000.org/). This changes the files' tags, not their sound.
2. Rescan the library on your server.
3. In WinSonic, add the songs to the queue again. Songs you downloaded before need to be downloaded again.

If the values are still missing, your server may not support them: it has to send the OpenSubsonic `replayGain` field.

---

## 📜 API contract

The API models in `Model/Api/OpenSubsonicModels.cs` are generated from the [OpenSubsonic contract](https://opensubsonic.github.io/docs/openapi/), pinned in `Model/OpenApi/openapi.json`. To move to the latest version, run `Model/OpenApi/generate.ps1 -Update`.

---

## 🩺 Logs

Logging is off by default. Turn it on in **Settings** → **Diagnostics**, where you can also open the folder with the two logs:

* `app.log`: every API call with the start of the server's response, the values in it the app couldn't read (marked `UNREADABLE`), and unexpected errors.
* `playback.log`: what the player did.

Your username, password and login token are removed from request URLs, but responses describe your library and may contain your username, so look through a log before sharing it.

---

## 🤝 Contributing

We welcome all contributions! Please follow these steps:

1. Fork the repository.
2. Create a feature branch: `git checkout -b feature/YourFeature`.
3. Commit your changes: `git commit -m "Add YourFeature"`.
4. Push to the branch: `git push origin feature/YourFeature`.
5. Open a Pull Request.

If you're new to open source, check out the issues labeled `good first issue` to get started.

---

## 🛡️ License

This project is licensed under the GNU General Public License v3.0. Please take a look at the [LICENSE](LICENSE.txt) file for details.

---

## 📬 Contact

Issues & Discussions: Please use the [GitHub Issues](https://github.com/Kikikan/WinSonic/issues) or [Discussions](https://github.com/Kikikan/WinSonic/discussions) tabs to report bugs, request features, or ask questions.

Thank you for trying **WinSonic**! 🎶 Contributions, feedback, and stars are greatly appreciated.

