//! Experiment, not part of Ridge: several local pages in WebView2 from a Rust window with its own
//! controls, to measure what WPF and .NET cost. It takes arguments of Ridge.Shell.Bench and prints the
//! same lines, so scripts/bench.ps1 can time both from outside.
//!
//!   ridge-native-window <fixture folder> --tabs N --load N      (1 to 20 tabs)
//!
//! It applies the refusals of BrowserRules.cs and serves the pages itself. README.md lists what it still
//! leaves out. None of that may be missing from a real replacement.
//!
//!   policy.rs   what a tab may open, load and show (no Windows)
//!   chrome.rs   controls, positions, keyboard and reading order (no Windows)
//!   shell.rs    the window and its state
//!   engine.rs   WebView2 and every refusal
//!   paint.rs    drawing and colours
//!   access.rs   screen-reader support
#![windows_subsystem = "windows"]
#![cfg_attr(not(windows), allow(dead_code))]

#[cfg(windows)]
mod access;
mod chrome;
#[cfg(windows)]
mod engine;
#[cfg(windows)]
mod paint;
mod policy;
#[cfg(windows)]
mod shell;

#[cfg(windows)]
fn main() {
    shell::main()
}

#[cfg(not(windows))]
fn main() {
    eprintln!("This program needs Windows. Elsewhere only its tests run.");
    std::process::exit(2);
}
