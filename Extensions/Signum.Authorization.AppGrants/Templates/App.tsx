import * as React from 'react'
import { AutoLine, EntityTable, MultiValueLine, TypeContext } from '@framework/Lines'
import { SearchValueLine } from '@framework/Search'
import { Navigator } from '@framework/Navigator'
import { toLite } from '@framework/Signum.Entities'
import { useForceUpdate } from '@framework/Hooks'
import MessageModal from '@framework/Modals/MessageModal'
import { AppClientSecretEmbedded, AppEntity, AppGrantsMessage, GrantEntity } from '../Signum.Authorization.AppGrants'
import { AppGrantsClient } from '../AppGrantsClient'

export default function App(p: { ctx: TypeContext<AppEntity> }): React.JSX.Element {
  const ctx = p.ctx.subCtx({ labelColumns: 3 });
  const forceUpdate = useForceUpdate();

  async function generateSecret() {
    const secret = await AppGrantsClient.API.generateSecret(toLite(ctx.value), null);
    await MessageModal.show({
      title: AppGrantsMessage.GenerateSecret.niceToString(),
      message: <div>{AppGrantsMessage.CopyThisSecretNowItWillNotBeShownAgain.niceToString()}<pre className="mt-2 user-select-all">{secret}</pre></div>,
      buttons: "ok",
    });
    ctx.frame!.onReload(await Navigator.API.fetchEntityPack(toLite(ctx.value)));
  }

  return (
    <div>
      <AutoLine ctx={ctx.subCtx(a => a.name)} />
      <AutoLine ctx={ctx.subCtx(a => a.description)} />
      <AutoLine ctx={ctx.subCtx(a => a.state)} readOnly />

      <fieldset className="mt-3">
        <legend className="lead">{AppGrantsMessage.OAuthClient.niceToString()}</legend>
        <AutoLine ctx={ctx.subCtx(a => a.origin)} readOnly />
        {/* A client metadata document is the source of these: the next refresh would overwrite an edit. */}
        <AutoLine ctx={ctx.subCtx(a => a.clientId)} readOnly={ctx.value.origin == "Metadata"} />
        <AutoLine ctx={ctx.subCtx(a => a.clientType)} onChange={forceUpdate} readOnly={ctx.value.origin == "Metadata"} />
        <MultiValueLine ctx={ctx.subCtx(a => a.redirectUrls)} readOnly={ctx.value.origin == "Metadata"} />
        {ctx.value.clientType == "Confidential" &&
          <EntityTable ctx={ctx.subCtx(a => a.clientSecrets)} create={false}
            columns={[
              { property: s => s.description },
              { property: s => s.creationDate, template: sctx => <AutoLine ctx={sctx.subCtx(s => s.creationDate, { readOnly: true })} /> },
              { property: s => s.expiresAt },
            ]}
            extraButtons={() => ctx.value.isNew ? [] : [
              <button key="generate" type="button" className="btn btn-sm btn-tertiary sf-generate-secret" onClick={generateSecret}>
                {AppGrantsMessage.GenerateSecret.niceToString()}
              </button>]} />}
      </fieldset>

      <fieldset className="mt-3">
        <legend className="lead">{AppGrantsMessage.Access.niceToString()}</legend>
        <AutoLine ctx={ctx.subCtx(a => a.skipConsent)} />
      </fieldset>

      {!ctx.value.isNew && <SearchValueLine ctx={ctx} findOptions={GrantEntity.findOptions(token => ({
        filterOptions: [token(g => g.entity.app).filter("EqualTo", ctx.value)]
      }))} />}
    </div>
  );
}
