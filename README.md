# Uniamuse

Very basic Universal Windows Platform arcade/amusement IC card reader app, made
for Windows Phones.

Currently supports reading from:
* Amusement IC
* AM.PASS / Legacy e-amusement
* Legacy AiMe (Untested)
* Legacy NESiCA (Untested)

TODO:
* 2016-2018 e-amusement
* Legacy Banapass

## Building

You probably want to use Visual Studio 2017 for this. Later versions might work,
but USB deployment to Windows Phone is broken, and you might have issues
elsewhere.

## Contributing

**This is a hobby project, if I wanted something prompted I'd do it myself.**
Don't submit AI-generated pull requests.

## Thanks

* [bsnk's Sega ALL.net docs](https://sega.bsnk.me/allnet/amusement_ic/)
* [bsnk's e-amusement card ID docs](https://eamuse.bsnk.me/cardid.html)
* [object-Object's flip_aic](https://github.com/object-Object/flip_aic/)
* [Flipper Zero firmware](https://github.com/flipperdevices/flipperzero-firmware/tree/dev/applications/main/nfc/plugins/supported_cards)
* [My Arcade Card Docs](https://github.com/InvoxiPlayGames/arcade-card-docs)

## Third-Party Libraries

This project uses Microsoft's "PcscSdk" library from the UWP NFC samples,
licensed under the MIT license.
