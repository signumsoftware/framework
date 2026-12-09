import * as React from 'react'
import { AutoLine, EntityLine, EntityTable, TypeContext } from '@framework/Lines'
import { SearchValueLine } from '@framework/Search'
import { AppEntity, AppRoleEmbedded, GrantEntity } from '../Signum.Authorization.AppGrants'

export default function App(p: { ctx: TypeContext<AppEntity> }): React.JSX.Element {
  const ctx = p.ctx;

  return (
    <div>
      <AutoLine ctx={ctx.subCtx(a => a.name)} />
      <AutoLine ctx={ctx.subCtx(a => a.clientId)} />
      <AutoLine ctx={ctx.subCtx(a => a.description)} />
      <AutoLine ctx={ctx.subCtx(a => a.state)} readOnly />
      <EntityTable ctx={ctx.subCtx(a => a.roles)} columns={[
        { property: r => r.role, template: rctx => <EntityLine ctx={rctx.subCtx(r => r.role)} /> },
        { property: r => r.mandatory },
      ]} />
      {!ctx.value.isNew && <SearchValueLine ctx={ctx} findOptions={GrantEntity.findOptions(token => ({
        filterOptions: [token(g => g.entity.app).filter("EqualTo", ctx.value)]
      }))} />}
    </div>
  );
}
