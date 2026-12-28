# Native window experiment

Not part of Ridge, and not a candidate for release. It answers one question: how much sooner could a page
appear if the window were written in Rust instead of C# with WPF?

It opens one local page in WebView2 with the same refusals as the application, and prints the same timing
lines, so the `opening` scenario of `apps/native-shell/scripts/bench.ps1` can time both.

It is the best case, not a fair replacement. It has a system title bar, painted text instead of controls, no
screen-reader support, no session lock or sweep and no runtime version floor.

Build for Windows: `cargo build --release --locked --target x86_64-pc-windows-gnu`. The program needs
Microsoft's `WebView2Loader.dll` (x64) beside it. On Linux it was linked with Zig 0.17.1 from PyPI, in a scratch folder.
