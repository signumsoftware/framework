import * as React from 'react'
import { AutoLine, EntityLine, TypeContext } from '@framework/Lines'
import { Navigator } from '@framework/Navigator'
import { GrantEntity } from '../Signum.Authorization.AppGrants'

export default function Grant(p: { ctx: TypeContext<GrantEntity> }): React.JSX.Element {
  const ctx = p.ctx;
  const ctxReadOnly = ctx.subCtx({ readOnly: true });

  const app = Navigator.useFetchInState(ctx.value.app);

  return (
    <div>
      <EntityLine ctx={ctxReadOnly.subCtx(g => g.app)} />
      {app?.description && <p className="text-muted">{app.description}</p>}
      <EntityLine ctx={ctx.subCtx(g => g.user)} readOnly={!ctx.value.isNew} />
      <AutoLine ctx={ctxReadOnly.subCtx(g => g.state)} />
      <AutoLine ctx={ctxReadOnly.subCtx(g => g.creationDate)} />
      <AutoLine ctx={ctxReadOnly.subCtx(g => g.lastLogin)} />
    </div>
  );
}
