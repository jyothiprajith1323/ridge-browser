//! The window's own controls, without Windows: which exist, where they are, what a key does, and how a
//! screen reader walks through them. Drawing, the mouse and accessibility all use this one description.

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Element {
    Label,
    Minimise,
    Maximise,
    Close,
    Strip,
    Tab(usize),
    Origin,
    Notice,
    Status,
}
use Element::*;

impl Element {
    pub fn takes_focus(self) -> bool {
        matches!(self, Minimise | Maximise | Close | Tab(_))
    }

    /// A number that stays the same for the life of the window.
    pub fn id(self) -> i32 {
        match self {
            Label => 1,
            Minimise => 2,
            Maximise => 3,
            Close => 4,
            Strip => 5,
            Origin => 6,
            Notice => 7,
            Status => 8,
            Tab(n) => 100 + n as i32,
        }
    }

    pub fn from_id(id: i32, tabs: usize) -> Option<Element> {
        [Label, Minimise, Maximise, Close, Strip, Origin, Notice, Status]
            .into_iter()
            .chain((0..tabs).map(Tab))
            .find(|e| e.id() == id)
    }
}

/// The accessibility tree in reading order. `None` is the window itself. The notice exists only while
/// it says something.
pub fn children(of: Option<Element>, tabs: usize, notice: bool) -> Vec<Element> {
    match of {
        None => [Label, Minimise, Maximise, Close, Strip, Origin, Notice, Status]
            .into_iter()
            .filter(|e| notice || *e != Notice)
            .collect(),
        Some(Strip) => (0..tabs).map(Tab).collect(),
        Some(_) => Vec::new(),
    }
}

pub fn parent(of: Element) -> Option<Element> {
    matches!(of, Tab(_)).then_some(Strip)
}

pub fn sibling(of: Element, forward: bool, tabs: usize, notice: bool) -> Option<Element> {
    let row = children(parent(of), tabs, notice);
    let at = row.iter().position(|e| *e == of)?;
    row.get(if forward { at + 1 } else { at.checked_sub(1)? }).copied()
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Key {
    Tab,
    F6,
    Left,
    Right,
    Home,
    End,
    Enter,
    Space,
    Digit(usize),
}

impl Key {
    /// Whether the window takes this key even while the page has the keyboard.
    pub fn leaves_page(self, ctrl: bool) -> bool {
        match self {
            Key::F6 => !ctrl,
            Key::Tab | Key::Digit(_) => ctrl,
            _ => false,
        }
    }
}

/// How the keyboard enters the page.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Way {
    First,
    Last,
    Back,
}

/// What the window has to do after a key.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Act {
    Nothing,
    /// `focus` has changed, or the keyboard has come back from the page.
    Focus,
    Press(Element),
    Select(usize),
    Page(Way),
}

/// Which tab is selected and which control has the keyboard. The tab strip is one stop for Tab; the
/// arrow keys move inside it without selecting, because selecting a tab starts its engine.
#[derive(Debug)]
pub struct Focus {
    tabs: usize,
    pub selected: usize,
    pub at: Element,
    pub in_page: bool,
}

impl Focus {
    pub fn new(tabs: usize) -> Self {
        Focus { tabs, selected: 0, at: Tab(0), in_page: false }
    }

    /// `page` is whether the selected page is on screen. A hidden page is never entered.
    pub fn key(&mut self, key: Key, ctrl: bool, shift: bool, page: bool) -> Act {
        if self.in_page && !key.leaves_page(ctrl) {
            return Act::Nothing;
        }
        let last = self.tabs - 1;
        match key {
            Key::Tab if ctrl && shift => Act::Select((self.selected + last) % self.tabs),
            Key::Tab if ctrl => Act::Select((self.selected + 1) % self.tabs),
            Key::Digit(n) if ctrl && !shift && (1..=self.tabs).contains(&n) => Act::Select(n - 1),
            _ if ctrl => Act::Nothing,
            Key::F6 if self.in_page => self.to(Tab(self.selected)),
            Key::F6 if page => Act::Page(Way::Back),
            Key::Tab => self.step(!shift, page),
            Key::Enter | Key::Space => Act::Press(self.at),
            Key::Left | Key::Right | Key::Home | Key::End => {
                let Tab(n) = self.at else { return Act::Nothing };
                self.to(Tab(match key {
                    Key::Left => (n + last) % self.tabs,
                    Key::Right => (n + 1) % self.tabs,
                    Key::Home => 0,
                    _ => last,
                }))
            }
            _ => Act::Nothing,
        }
    }

    /// Tab or Shift+Tab went past the page's last or first item.
    pub fn leave_page(&mut self, forward: bool) -> Act {
        self.to(if forward { Minimise } else { Tab(self.selected) })
    }

    pub fn to(&mut self, element: Element) -> Act {
        self.at = element;
        self.in_page = false;
        Act::Focus
    }

    pub fn select(&mut self, tab: usize) {
        self.selected = tab;
        if matches!(self.at, Tab(_)) {
            self.at = Tab(tab);
        }
    }

    fn step(&mut self, forward: bool, page: bool) -> Act {
        let strip = Tab(self.selected);
        match (self.at, forward) {
            (Minimise, true) => self.to(Maximise),
            (Maximise, true) => self.to(Close),
            (Close, true) => self.to(strip),
            (Close, false) => self.to(Maximise),
            (Maximise, false) => self.to(Minimise),
            (Minimise, false) if page => Act::Page(Way::Last),
            (Minimise, false) => self.to(strip),
            (_, true) if page => Act::Page(Way::First),
            (_, true) => self.to(Minimise),
            (_, false) => self.to(Close),
        }
    }
}

#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub struct Area {
    pub left: i32,
    pub top: i32,
    pub right: i32,
    pub bottom: i32,
}

impl Area {
    pub fn holds(&self, x: i32, y: i32) -> bool {
        x >= self.left && x < self.right && y >= self.top && y < self.bottom
    }

    pub fn inset(&self, by: i32) -> Area {
        Area { left: self.left + by, top: self.top + by, right: self.right - by, bottom: self.bottom - by }
    }
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Hit {
    TopLeft,
    Top,
    TopRight,
    Caption,
    On(Element),
    Nothing,
}

/// Every position in pixels of the window's client area, for one size and scale. The measures are
/// those of ShellWindow.xaml, in units of 1/96 inch.
#[derive(Clone, Debug, Default)]
pub struct Layout {
    pub dpi: i32,
    width: i32,
    title: i32,
    pub buttons: [Area; 3],
    pub label: Area,
    pub strip: Area,
    pub tabs: Vec<Area>,
    pub origin: Area,
    pub page: Area,
    pub status: Area,
}

impl Layout {
    pub fn new(width: i32, height: i32, dpi: i32, tabs: usize) -> Self {
        let px = |units: i32| scale(units, dpi);
        // A window being minimised can report no size at all. Every area keeps at least one pixel.
        let area = |left: i32, top: i32, right: i32, bottom: i32| Area {
            left,
            top,
            right: right.max(left + 1),
            bottom: bottom.max(top + 1),
        };
        let button = |from_right: i32| {
            let right = width - px(10 + 48 * from_right);
            area(right - px(44), px(5), right, px(39))
        };
        let buttons = [button(2), button(1), button(0)];
        let strip = area(px(14), px(46), width - px(14), px(83));
        // At the usual width while they fit; then narrower, so that no tab is ever out of reach.
        let count = tabs.max(1) as i32;
        let room = strip.right - strip.left;
        let roomy = count * px(108) - px(8) <= room;
        let gap = if roomy { px(8) } else { px(2) };
        let edge = |n: i32| strip.left + if roomy { n * px(108) } else { n * (room + gap) / count };
        Layout {
            dpi,
            width,
            title: px(44),
            buttons,
            label: area(px(16), 0, buttons[0].left - px(8), px(44)),
            tabs: (0..count).map(|n| area(edge(n), strip.top, edge(n + 1) - gap, strip.bottom)).collect(),
            strip,
            origin: area(px(16), px(89), width - px(16), px(119)),
            page: area(px(16), px(127), width - px(16), height - px(30)),
            status: area(px(16), height - px(30), width - px(16), height),
        }
    }

    pub fn area(&self, element: Element) -> Area {
        match element {
            Label => self.label,
            Minimise => self.buttons[0],
            Maximise => self.buttons[1],
            Close => self.buttons[2],
            Strip => self.strip,
            Tab(n) => self.tabs.get(n).copied().unwrap_or_default(),
            Origin => self.origin,
            Notice => self.page,
            Status => self.status,
        }
    }

    /// `edge` is the height of the resize border along the top, which is part of the client area
    /// because the window draws its own title bar. It is 0 while the window is maximised.
    pub fn hit(&self, x: i32, y: i32, edge: i32) -> Hit {
        if (0..edge).contains(&y) {
            return if x < 2 * edge {
                Hit::TopLeft
            } else if x >= self.width - 2 * edge {
                Hit::TopRight
            } else {
                Hit::Top
            };
        }
        let on = [Minimise, Maximise, Close]
            .into_iter()
            .chain((0..self.tabs.len()).map(Tab))
            .find(|e| self.area(*e).holds(x, y));
        match on {
            Some(element) => Hit::On(element),
            None if (0..self.title).contains(&y) => Hit::Caption,
            None => [Strip, Origin, Notice, Status]
                .into_iter()
                .find(|e| self.area(*e).holds(x, y))
                .map_or(Hit::Nothing, Hit::On),
        }
    }
}

pub fn scale(units: i32, dpi: i32) -> i32 {
    (units * dpi + 48) / 96
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn tab_goes_round_every_stop_and_back() {
        let mut focus = Focus::new(3);
        focus.select(1);
        focus.to(Minimise);
        for stop in [Maximise, Close, Tab(1)] {
            assert_eq!((focus.key(Key::Tab, false, false, true), focus.at), (Act::Focus, stop));
        }
        assert_eq!(focus.key(Key::Tab, false, false, true), Act::Page(Way::First));
        focus.in_page = true;
        assert_eq!((focus.leave_page(true), focus.at, focus.in_page), (Act::Focus, Minimise, false));
        assert_eq!(focus.key(Key::Tab, false, true, true), Act::Page(Way::Last));
        focus.in_page = true;
        assert_eq!((focus.leave_page(false), focus.at), (Act::Focus, Tab(1)));
        for stop in [Close, Maximise, Minimise] {
            assert_eq!((focus.key(Key::Tab, false, true, true), focus.at), (Act::Focus, stop));
        }
    }

    #[test]
    fn a_hidden_page_is_never_entered() {
        let mut focus = Focus::new(2);
        assert_eq!(focus.key(Key::F6, false, false, false), Act::Nothing);
        assert_eq!((focus.key(Key::Tab, false, false, false), focus.at), (Act::Focus, Minimise));
        assert_eq!((focus.key(Key::Tab, false, true, false), focus.at), (Act::Focus, Tab(0)));
    }

    #[test]
    fn arrows_move_without_selecting() {
        let mut focus = Focus::new(3);
        for (key, at) in [(Key::Left, 2), (Key::Right, 0), (Key::Right, 1), (Key::End, 2), (Key::Home, 0), (Key::Right, 1)] {
            assert_eq!((focus.key(key, false, false, true), focus.at), (Act::Focus, Tab(at)));
        }
        assert_eq!(focus.selected, 0);
        assert_eq!(focus.key(Key::Enter, false, false, true), Act::Press(Tab(1)));
        assert_eq!(focus.key(Key::Space, false, false, true), Act::Press(Tab(1)));
        focus.to(Close);
        assert_eq!((focus.key(Key::Left, false, false, true), focus.at), (Act::Nothing, Close));
        assert_eq!((focus.key(Key::Tab, false, false, true), focus.at), (Act::Focus, Tab(0)), "back at the selected tab");
    }

    #[test]
    fn shortcuts_work_from_the_page_too() {
        for in_page in [false, true] {
            let mut focus = Focus::new(3);
            focus.in_page = in_page;
            assert_eq!(focus.key(Key::Tab, true, false, true), Act::Select(1));
            assert_eq!(focus.key(Key::Tab, true, true, true), Act::Select(2));
            assert_eq!(focus.key(Key::Digit(3), true, false, true), Act::Select(2));
            assert_eq!(focus.key(Key::Digit(4), true, false, true), Act::Nothing);
            assert_eq!(focus.key(Key::Digit(1), false, false, true), Act::Nothing);
        }
        let mut focus = Focus::new(3);
        assert_eq!(focus.key(Key::F6, false, false, true), Act::Page(Way::Back));
        focus.in_page = true;
        assert_eq!(focus.key(Key::Tab, false, false, true), Act::Nothing, "the page's own key");
        assert_eq!(focus.key(Key::Enter, false, false, true), Act::Nothing);
        assert_eq!((focus.key(Key::F6, false, false, true), focus.at, focus.in_page), (Act::Focus, Tab(0), false));
    }

    #[test]
    fn one_tab_alone() {
        let mut focus = Focus::new(1);
        assert_eq!(focus.key(Key::Tab, true, false, true), Act::Select(0));
        assert_eq!((focus.key(Key::Left, false, false, true), focus.at), (Act::Focus, Tab(0)));
    }

    /// Every size, scale and number of tabs: inside the window, in order, and apart.
    #[test]
    fn nothing_overlaps_or_leaves_the_window() {
        for dpi in [96, 120, 144, 192, 288] {
            for (w, h) in [(640, 420), (1100, 720), (2560, 1400)] {
                for tabs in 1..=20 {
                    let (width, height) = (scale(w, dpi), scale(h, dpi));
                    let layout = Layout::new(width, height, dpi, tabs);
                    let mut all = vec![layout.label];
                    all.extend(layout.buttons);
                    all.extend(&layout.tabs);
                    all.extend([layout.origin, layout.page, layout.status]);
                    for (i, a) in all.iter().enumerate() {
                        assert!(a.left >= 0 && a.top >= 0 && a.right <= width && a.bottom <= height, "{a:?}");
                        assert!(a.right - a.left >= scale(20, dpi) && a.bottom > a.top, "{a:?}");
                        for b in &all[i + 1..] {
                            let apart = a.right <= b.left || b.right <= a.left || a.bottom <= b.top || b.bottom <= a.top;
                            assert!(apart, "{a:?} {b:?} at {dpi} with {tabs}");
                        }
                    }
                }
            }
        }
        // While the window is minimised.
        Layout::new(0, 0, 96, 20);
    }

    #[test]
    fn hit_testing() {
        let layout = Layout::new(1100, 720, 96, 20);
        let middle = |e: Element| {
            let a = layout.area(e);
            layout.hit((a.left + a.right) / 2, (a.top + a.bottom) / 2, 8)
        };
        for e in [Minimise, Maximise, Close, Origin, Notice, Status].into_iter().chain((0..20).map(Tab)) {
            assert_eq!(middle(e), Hit::On(e));
        }
        assert_eq!(middle(Label), Hit::Caption);
        let close = layout.area(Close);
        // The border wins over a button below it, and is gone when maximised.
        assert_eq!(layout.hit(close.left + 5, 6, 8), Hit::Top);
        assert_eq!(layout.hit(close.left + 5, 6, 0), Hit::On(Close));
        assert_eq!((layout.hit(3, 0, 8), layout.hit(1097, 0, 8)), (Hit::TopLeft, Hit::TopRight));
        assert_eq!(layout.hit(-5, 300, 8), Hit::Nothing);
    }

    /// bench.ps1 waits for the page's colour at x = 60, halfway down.
    #[test]
    fn the_benchmarks_pixel_is_on_the_page() {
        for dpi in [96, 120, 144, 192] {
            let layout = Layout::new(scale(1100, dpi), scale(720, dpi), dpi, 1);
            assert!(layout.page.holds(60 - scale(8, dpi), scale(360, dpi)), "{dpi}");
        }
    }

    #[test]
    fn the_accessibility_tree_is_whole() {
        for notice in [false, true] {
            let top = children(None, 4, notice);
            assert_eq!(top.contains(&Notice), notice);
            for row in [top, children(Some(Strip), 4, notice)] {
                assert_eq!((sibling(row[0], false, 4, notice), sibling(row[row.len() - 1], true, 4, notice)), (None, None));
                for pair in row.windows(2) {
                    assert_eq!(sibling(pair[0], true, 4, notice), Some(pair[1]));
                    assert_eq!(sibling(pair[1], false, 4, notice), Some(pair[0]));
                }
                for e in row {
                    assert_eq!(Element::from_id(e.id(), 4), Some(e));
                }
            }
        }
        assert_eq!((parent(Tab(2)), parent(Strip)), (Some(Strip), None));
        assert_eq!(Element::from_id(104, 4), None);
    }
}
