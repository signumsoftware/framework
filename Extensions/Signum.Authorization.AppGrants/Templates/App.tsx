import * as React from 'react'
import { AutoLine, TypeContext } from '@framework/Lines'
import { SearchValueLine } from '@framework/Search'
import { AppEntity, GrantEntity } from '../Signum.Authorization.AppGrants'

export default function App(p: { ctx: TypeContext<AppEntity> }): React.JSX.Element {
  const ctx = p.ctx;

  return (
    <div>
      <AutoLine ctx={ctx.subCtx(a => a.name)} />
      <AutoLine ctx={ctx.subCtx(a => a.clientId)} />
      <AutoLine ctx={ctx.subCtx(a => a.description)} />
      <AutoLine ctx={ctx.subCtx(a => a.state)} readOnly />
      {!ctx.value.isNew && <SearchValueLine ctx={ctx} findOptions={GrantEntity.findOptions(token => ({
        filterOptions: [token(g => g.entity.app).filter("EqualTo", ctx.value)]
      }))} />}
    </div>
  );
}
