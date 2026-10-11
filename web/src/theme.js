const KEY = "stupidit-theme"
const THEMES = new Set(["ink", "island", "pixel"])

export function getTheme() {
  try {
    const saved = localStorage.getItem(KEY)
    return THEMES.has(saved) ? saved : "ink"
  } catch {
    return "ink"
  }
}

export function applyTheme(id) {
  const theme = THEMES.has(id) ? id : "ink"
  document.documentElement.dataset.theme = theme
  try {
    localStorage.setItem(KEY, theme)
  } catch {
    // 无法写入时只在当前页面生效
  }
  return theme
}
