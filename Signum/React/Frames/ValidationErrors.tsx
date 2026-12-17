import * as React from 'react'
import { Dic } from '../Globals'
import { ModifiableEntity } from '../Signum.Entities'
import { GraphExplorer } from '../Reflection'
import { useForceUpdate } from '../Hooks';
import { ErrorCount } from './ErrorCount';
import "./Frames.css"


export interface ValidationErrorsHandle {
  forceUpdate() : void; 
}


export function ValidationErrors(p: { entity: ModifiableEntity, prefix: string, ref?: React.Ref<ValidationErrorsHandle> }): React.JSX.Element | null {

  const forceUpdate = useForceUpdate();

  React.useImperativeHandle(p.ref, () => ({ forceUpdate }), []);

  const modelState = GraphExplorer.collectModelState(p.entity, p.prefix);

  if (!modelState || Dic.getKeys(modelState).length == 0)
    return null;

  // role="alert" so the summary is announced when it appears after a failed save. Until now it was inserted
  // silently, which is why a screen reader reported the field as invalid but never said why (WCAG 4.1.3).
  // "alert" rather than "status": this interrupts, which is right for an error blocking the save.
  // The role goes on a wrapper, not on the <ul>: a role replaces the element's own, so role="alert" on the
  // list made it stop being a list and left every <li> an orphan - axe reports both halves. A plain div
  // announces just the same and the list stays a list.
  return (
    <div role="alert">
    <ul className="validaton-summary alert alert-danger">
      {/* A button inside each entry, because the click on the <li> that jumps to the field could not be
          reached from the keyboard (WCAG 2.1.1). Inside, not role="button" on the <li>: that would end the
          list, as the role="alert" note above explains. It looks like the text it replaces until it is hovered
          or focused, see .sf-validation-entry in Frames.css. */}
      {/* One entry for each error, not for each property: a property that reports several independent
          ones at once (the uploads that are missing, see ErrorCount.separator) has a line of its own on
          screen for each of them, and an entry leads to one place. */}
      {Dic.map(modelState, (key, value) => ErrorCount.getLines(value).map((line, i) => <li
        key={key + "|" + i}
        title={key.after(p.prefix + ".")}>
        <button type="button" className="sf-validation-entry" onClick={() => handleOnClick(key, line)}>
          {line}
        </button>
      </li>))}
    </ul>
    </div>
  );

  function handleOnClick(key: string, line: string, clicked: Set<Element> = new Set()) {

    // Several lines can stand for the same property, each one for the part of its error that contains its
    // data-error-filter. The ones that claim this line that way go first, then the ones that take any.
    var result = Array.from(document.querySelectorAll<HTMLElement>(`[data-error-path='${key}']`))
      .filter(e => ErrorCount.matches(line, e.dataset.errorFilter) && e.checkVisibility())
      .orderBy(e => e.dataset.errorFilter == null ? 1 : 0)
      .firstOrNull();

    if (result != null) {
      result.scrollIntoView({
        behavior: 'smooth',
        block: 'nearest',
        inline: 'nearest'
      });
      var input = result.querySelector("button, [href], input, select, textarea, [tabindex]:not([tabindex='-1'])");
      if (input)
        (input as HTMLInputElement).focus();
    } else {
      var subKey = key.tryBeforeLast(".");
      while (subKey) {
        var container = document.querySelector(`[data-error-container='${subKey}']`);
        if (container) {
          (container as HTMLElement).dispatchEvent(new Event("openError"));
          setTimeout(() => handleOnClick(key, line, clicked), 200);

          return;
        }

        subKey = subKey.tryBeforeLast(".");
      }

      // The line is in a tab or an accordion item that is not open: the ErrorCount in its header counts this
      // error, and a click on it is a click on the header. One header at a time, outermost first - the
      // badge of an accordion item inside a tab is only on screen once the tab is. Never the same badge
      // twice, so an error without a line of its own can not toggle a header for ever.
      var badge = ErrorCount.findClosed(key, line, clicked);
      if (badge) {
        clicked.add(badge);
        badge.click();
        setTimeout(() => handleOnClick(key, line, clicked), 200);
      }
    }
  }
}
