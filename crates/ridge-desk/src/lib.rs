//! Ridge desktop windows. A read-only activity viewer and a review window that can show and
//! deny a request but can never approve one. See docs/desktop.md.
#![forbid(unsafe_code)]
pub mod decision;
pub mod review;
#[cfg(target_os = "linux")]
pub mod session;
pub mod theme;
pub mod trust;
pub mod viewer;
