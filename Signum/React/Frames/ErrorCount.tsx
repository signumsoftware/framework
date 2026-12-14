import * as React from 'react'
import { classes } from '../Globals'
import { OperationMessage } from '../Signum.Entities'
import { getLambdaMembers, GraphExplorer, LambdaMember } from '../Reflection'
import { TypeContext } from '../TypeContext'

/**
 * What an ErrorCount counts: every error of a property and of anything under it, so `a => a.bankDetails`
 * takes the errors of `bankDetails.iban` with it.
 *
 * The object form is for a property that several places share (one MList of files shown as an upload per
 * file type, say). Its error is one message with an error for each of those places (see ErrorCount.separator),
 * and `filter` is the text the ones of this place contain. The line on screen has to say the same in
 * data-error-filter, next to its data-error-path, or the validation summary can not tell the places apart.
 */
export type ErrorCountProperty<T> =
  ((val: T) => unknown) |
  { property: (val: T) => unknown, filter: string };

export interface ErrorCountProps<T> {
  ctx: TypeContext<T>;
  /** Left out, every error under ctx counts. */
  props?: ErrorCountProperty<T>[];
  className?: string;
}

/**
 * The number of validation errors under some properties, for the header of the tab or accordion item that
 * holds their lines. Renders nothing while there are none. A message can hold several errors (see
 * ErrorCount.separator), and each one counts: it is what the validation summary has an entry for.
 *
 * It also is how ValidationErrors gets to a line that is not on screen: the badge names the errors it counts
 * in data-error-keys, and the summary clicks the badge of an entry it can not find. The click bubbles to the
 * header the badge sits in, which is what opens the tab or the accordion item - so the badge has to be inside
 * the element that reacts to the click, and that element should say whether it is open (aria-selected or
 * aria-expanded), or an open accordion item is closed by the click meant to open it.
 */
export function ErrorCount<T>(p: ErrorCountProps<T>): React.ReactElement | null {

  const errors = ErrorCount.getErrors(p.ctx, p.props);

  if (errors.count == 0)
    return null;

  const title = OperationMessage._0Errors.niceToString(errors.count);

  return (
    <span className={classes("badge bg-danger sf-error-count", p.className)}
      data-error-keys={JSON.stringify(errors.keys)}
      title={title}
      aria-label={title}>
      {errors.count}
    </span>
  );
}

export namespace ErrorCount {

  /**
   * A model state key an ErrorCount counts, in the form ValidationErrors and data-error-path use. With a
   * filter, only the lines of its message that contain it.
   */
  export interface ErrorKey {
    key: string;
    filter?: string;
  }

  export function getErrors<T>(ctx: TypeContext<T>, props?: ErrorCountProperty<T>[]): { count: number, keys: ErrorKey[] } {

    //ctx does not have to be the root: the keys start with ctx.prefix either way, which is what the lines
    //write in data-error-path.
    if (props == undefined) {
      const errors = collect(ctx.value, ctx.prefix, ctx.error);
      const keys = Object.keys(errors);
      return { count: keys.sum(key => errors[key].length), keys: keys.map(key => ({ key })) };
    }

    const keys: ErrorKey[] = [];
    let count = 0;

    props.forEach(prop => {
      const lambda = typeof prop == "function" ? prop : prop.property;
      const filter = typeof prop == "function" ? undefined : prop.filter;

      //Only what hangs from the property is walked, not the whole of ctx.value for every ErrorCount on it
      const p = resolve(ctx.value, getLambdaMembers(lambda));
      if (p == undefined)
        return;

      const errors = collect(p.value, ctx.prefix + p.suffix, p.error);

      for (const key in errors) {
        if (keys.some(k => k.key == key && k.filter == filter))
          continue;

        const lines = errors[key].filter(line => matches(line, filter)).length;
        if (lines > 0) {
          count += lines;
          keys.push(filter == undefined ? { key } : { key, filter });
        }
      }
    });

    return { count, keys };
  }

  /**
   * What stands between the errors of a property that reports several independent ones at once: a line
   * break and a zero-width space, Validator.ErrorSeparator on the server. A plain line break does not
   * separate anything, an error can run over several lines.
   */
  export const separator: string = "\n" + String.fromCharCode(0x200B);

  /** The errors in the messages of a model state entry, see `separator`. */
  export function getLines(messages: string[]): string[] {
    return messages.flatMap(m => m.split(separator)).filter(line => line.length > 0);
  }

  /** Whether an error line belongs to something that only takes the lines containing `filter`. */
  export function matches(line: string, filter: string | null | undefined): boolean {
    return filter == null || line.contains(filter);
  }

  /** The ErrorCount on screen that counts this error line and whose header is not open yet, if any. */
  export function findClosed(key: string, line: string, except?: Set<Element>): HTMLElement | undefined {
    return Array.from(document.querySelectorAll<HTMLElement>("[data-error-keys]"))
      .filter(e => !except?.has(e) && e.checkVisibility() && !isOpen(e))
      .firstOrNull(e => (JSON.parse(e.dataset.errorKeys!) as ErrorKey[]).some(k => k.key == key && matches(line, k.filter))) ?? undefined;
  }

  function isOpen(badge: HTMLElement): boolean {
    const header = badge.closest("[aria-selected], [aria-expanded]");
    return header != null && (header.getAttribute("aria-selected") == "true" || header.getAttribute("aria-expanded") == "true");
  }

  /**
   * The error lines of one property, by model state key: its own, which the entity that has the property
   * keeps ("bankDetails is not set"), and when its value is something that can hold errors itself - an
   * embedded entity, an MList, a lite with its entity - everything under it.
   */
  function collect(value: unknown, prefix: string, ownError: string | undefined): { [key: string]: string[] } {

    const result: { [key: string]: string[] } = {};

    if (ownError)
      result[prefix] = getLines([ownError]);

    if (value != null && typeof value == "object" && !(value instanceof Date)) {
      const modelState = GraphExplorer.collectModelState(value as any, prefix);

      for (const key in modelState)
        result[key] = getLines(modelState[key]);
    }

    return result;
  }

  /**
   * The value a lambda leads to, its own error and its suffix, as createBinding works them out - but a part
   * on the way that is null is no reason to fail: there is nothing there, so there are no errors either.
   */
  function resolve(root: any, members: LambdaMember[]): { value: unknown, error: string | undefined, suffix: string } | undefined {

    let value = root;
    let error: string | undefined = undefined;
    let suffix = "";

    for (const m of members) {
      if (value == null)
        return undefined;

      switch (m.type) {
        case "Member":
          error = value.error?.[m.name];
          value = value[m.name];
          suffix += "." + m.name;
          break;
        case "Mixin":
          error = undefined;
          value = value.mixins?.[m.name];
          suffix += ".mixins[" + m.name + "]";
          break;
        case "Indexer":
          error = undefined;
          value = value[parseInt(m.name)]?.element;
          suffix += "[" + m.name + "].element";
          break;
      }
    }

    return { value, error, suffix };
  }
}
