import * as React from 'react'
import { AutoLine, EntityCheckboxList, EntityLine, TypeContext } from '@framework/Lines'
import { Navigator } from '@framework/Navigator'
import { getToString } from '@framework/Signum.Entities'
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
      {app && <EntityCheckboxList ctx={ctx.subCtx(g => g.roles)}
        data={app.roles.map(r => r.element.role)}
        onRenderCheckbox={ric => {
          const lite = ric.row.entity!;
          const mandatory = app.roles.some(r => r.element.mandatory && r.element.role.id == lite.id);
          return (
            <label>
              <input type="checkbox" className="form-check-input" checked={ric.checked} disabled={mandatory || ctx.readOnly}
                onChange={e => ric.controller.handleOnChange(e, lite)} />
              {" "}{getToString(lite)}{mandatory ? " *" : ""}
            </label>
          );
        }} />}
      <AutoLine ctx={ctxReadOnly.subCtx(g => g.state)} />
      <AutoLine ctx={ctxReadOnly.subCtx(g => g.creationDate)} />
      <AutoLine ctx={ctxReadOnly.subCtx(g => g.lastLogin)} />
    </div>
  );
}
