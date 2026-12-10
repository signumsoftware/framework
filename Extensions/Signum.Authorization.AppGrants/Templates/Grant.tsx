import * as React from 'react'
import { AutoLine, EntityLine, TypeContext } from '@framework/Lines'
import { Navigator } from '@framework/Navigator'
import { GrantEntity } from '../Signum.Authorization.AppGrants'

/**
 * Also rendered by the consent page (AuthorizePage, with consent = true): there the user cannot be changed.
 * Read-only is set per line, not through the context, so that Host lines inserted next to them stay editable.
 */
export default function Grant(p: { ctx: TypeContext<GrantEntity>, consent?: boolean }): React.JSX.Element {
  const ctx = p.ctx.subCtx({ labelColumns: 3 });
  const isConsent = p.consent == true;

  const app = Navigator.useFetchInState(ctx.value.app);

  return (
    <div>
      <EntityLine ctx={ctx.subCtx(g => g.app)} readOnly helpText={app?.description} />
      <EntityLine ctx={ctx.subCtx(g => g.user)} readOnly={!ctx.value.isNew || isConsent} />
      {!ctx.value.isNew && !isConsent && <>
        <AutoLine ctx={ctx.subCtx(g => g.state)} readOnly />
        <AutoLine ctx={ctx.subCtx(g => g.creationDate)} readOnly />
        <AutoLine ctx={ctx.subCtx(g => g.lastLogin)} readOnly />
      </>}
    </div>
  );
}
