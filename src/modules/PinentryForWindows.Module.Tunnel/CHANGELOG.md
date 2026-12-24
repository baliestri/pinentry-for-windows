# Pinentry For Windows Changelog

## [1.0.0] - 2026-12-24

### ⛰️  Features

- *(tunnel)* Report the state of the tunnel in pfw doctor - ([956a637](https://github.com/baliestri/pinentry-for-windows/commit/956a637385e5caa6e2f71fd92e59572340359bed))
- *(tunnel)* Add allow, deny, status and configure - ([76cfcf5](https://github.com/baliestri/pinentry-for-windows/commit/76cfcf52cc9d397e9b70b8edea7df7caeeed4db9))
- *(tunnel)* Run the tunnel in the background or as a systemd service - ([63fc25a](https://github.com/baliestri/pinentry-for-windows/commit/63fc25ae3cfc2d73a98036e9871471d881c551b8))
- *(tunnel)* Serve agent sockets over broker channels in WSL2 - ([220dbda](https://github.com/baliestri/pinentry-for-windows/commit/220dbda25bf39114fe38f21eacf09769e07abfcc))
- *(tunnel)* Serve broker sessions on Windows - ([e7c80f7](https://github.com/baliestri/pinentry-for-windows/commit/e7c80f77827a697fa816fbd0a4c22b0d36f575b3))
- *(tunnel)* Take turns at the SSH agent across processes - ([e17099a](https://github.com/baliestri/pinentry-for-windows/commit/e17099a9315e9f2d5aafb1c18aee6c58b5fda170))
- *(tunnel)* Filter SSH agent requests on Windows - ([80370d3](https://github.com/baliestri/pinentry-for-windows/commit/80370d3a591af740efe655bc512a5faf96b8e384))
- *(tunnel)* Enable and disable forwarding targets - ([c4179ce](https://github.com/baliestri/pinentry-for-windows/commit/c4179ce5c790a1b819c7cf283f47d11cb37af841))

### 🐛 Bug Fixes

- *(tunnel)* Print the SSH_AUTH_SOCK line only when it is needed - ([6de09b4](https://github.com/baliestri/pinentry-for-windows/commit/6de09b41c22d7dd9f1677edfa1058ff235c2c7ce))

### Build

- *(tunnel)* Add the tunnel module project - ([3ae2f29](https://github.com/baliestri/pinentry-for-windows/commit/3ae2f296b48137513a690a1dbe2bffc3ed8ebfe7))

