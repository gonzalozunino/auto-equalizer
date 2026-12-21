# Code signing policy

Free code signing provided by [SignPath.io](https://about.signpath.io/), certificate by
[SignPath Foundation](https://signpath.org/).

Windows releases of AutoEqualizer (`AutoEqualizer-Setup.exe` and `AutoEqualizer.exe`) are built from this
repository's source by GitHub Actions and signed through SignPath. Only binaries built from this repository
are signed. Each release is approved by hand before it is signed.

## Team roles

| Role | Members |
| --- | --- |
| Committers and reviewers | [gonzalozunino](https://github.com/gonzalozunino) |
| Approvers | [gonzalozunino](https://github.com/gonzalozunino) |

- **Committers** may change the source code without further review.
- **Reviewers** review every change proposed by anyone who is not a committer before it is merged.
- **Approvers** approve every signing request.

All team members use multi-factor authentication for GitHub and SignPath.

## Third-party components

The installer also contains Equalizer APO 1.4.2, unmodified, under the GPL-2.0, which is not built by this
project. Its installer is downloaded from the official project, checked against a pinned SHA-256 hash, and
included as is. See [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).

## Privacy

AutoEqualizer sends the title and artist of the playing song to Apple's iTunes Search API to find its
genre, and nothing else. This can be turned off during installation and in the app's settings. See the
[privacy policy](PRIVACY.md).

## System changes

The installer tells you before it changes your system: it installs Equalizer APO (which asks you to choose
your audio devices and may need a restart) and, if you tick it, starts AutoEqualizer with Windows. The app
points Equalizer APO's `config.txt` at its own preset file after keeping a backup
(`config.before-autoequalizer.txt`). Everything is removed with **Settings → Apps → AutoEqualizer →
Uninstall**; Equalizer APO has its own uninstaller.
