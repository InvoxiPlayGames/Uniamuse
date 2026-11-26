# Uniamuse

Very basic Universal Windows Platform arcade/amusement IC card reader app.

Currently supports reading from:
* Amusement IC
* "Legacy" e-amusement
* AM-PASS

TODO:
* Legacy AiMe
* Legacy Banapass
* Legacy NESiCA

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

## Third-Party Libraries

This project uses Microsoft's "PcscSdk" library from the UWP NFC samples,
licensed under the MIT license.
