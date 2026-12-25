//! Whether a window here can trust that input came from a human at the keyboard or mouse.
//!
//! No supported display backend currently gives that evidence, so there is no "trusted" value
//! to return and no approve control to enable. Adding one needs a new variant, a documented
//! proof and a review. Sources and reasoning: docs/desktop.md.

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Blocked {
    pub backend: &'static str,
    pub reason: &'static str,
}

const X11: Blocked = Blocked {
    backend: "X11 or XWayland",
    reason: "Any program in the same X session can inject keys and clicks (XTEST) that this window cannot tell apart from yours.",
};
const WAYLAND: Blocked = Blocked {
    backend: "Wayland",
    reason: "The window cannot ask the compositor where an input event came from. Virtual keyboards and remote desktop input look the same as yours.",
};
const WSL: Blocked = Blocked {
    backend: "WSLg",
    reason: "Input arrives through a remote desktop bridge from Windows, where other programs can inject it.",
};
const WINDOWS: Blocked = Blocked {
    backend: "Windows desktop",
    reason: "Programs of the same user can send synthetic input, and Windows review is disabled by default.",
};
const OTHER: Blocked = Blocked {
    backend: "this display system",
    reason: "No method to verify where input came from is implemented.",
};

pub fn classify(windows: bool, linux: bool, wsl: bool, wayland: bool, x11: bool) -> Blocked {
    if windows {
        WINDOWS
    } else if !linux {
        OTHER
    } else if wsl {
        WSL
    } else if wayland {
        WAYLAND
    } else if x11 {
        X11
    } else {
        OTHER
    }
}

pub fn current() -> Blocked {
    let set = |name| std::env::var_os(name).is_some_and(|v| !v.is_empty());
    classify(
        cfg!(windows),
        cfg!(target_os = "linux"),
        set("WSL_DISTRO_NAME"),
        set("WAYLAND_DISPLAY"),
        set("DISPLAY"),
    )
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn every_backend_is_blocked_with_a_reason() {
        for bits in 0..32u8 {
            let b = |i: u8| bits & (1u8 << i) != 0u8;
            let blocked = classify(b(0), b(1), b(2), b(3), b(4));
            assert!(!blocked.reason.is_empty() && !blocked.backend.is_empty());
        }
        assert_eq!(classify(false, true, false, false, true), X11);
        assert_eq!(classify(false, true, false, true, true), WAYLAND);
        assert_eq!(classify(false, true, true, true, true), WSL);
        assert_eq!(classify(true, false, false, false, false), WINDOWS);
    }
}
