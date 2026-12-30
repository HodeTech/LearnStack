/** Compare a live select with the browser's initial selection, including disabled placeholders. */
export function selectChanged(control: HTMLSelectElement) {
  const options = Array.from(control.options);
  if (control.multiple) return options.some((option) => option.selected !== option.defaultSelected);
  // A single-row select without an explicit default starts at its first enabled option.
  const explicit = options.findLastIndex((option) => option.defaultSelected);
  const baseline =
    explicit !== -1 || control.size > 1
      ? explicit
      : options.findIndex((option) => !option.matches(':disabled'));
  return control.selectedIndex !== baseline;
}
