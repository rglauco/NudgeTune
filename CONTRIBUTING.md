# Contributing

Thanks for helping! Keep it simple:

- **Bugs and ideas:** open an issue. For bugs, say your OS, how you installed libmpv, and the file type.
- **Code:** fork, make a focused change, run `dotnet test` (needs mpv and ffmpeg), open a pull request.
- **License:** by contributing you agree that your work is released under the project's [AGPL-3.0-or-later](LICENSE) license. Please add `Signed-off-by: Your Name <you@example.com>` to your commits (`git commit -s`).
- **Playback code:** changes to how speed or pitch are applied (`PlayerEngine`) must keep the live-change click tests passing; see the notes in that file.
