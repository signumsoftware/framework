import * as React from 'react'
import * as AppContext from '@framework/AppContext'
import { QueryString } from '@framework/QueryString'
import { useAPI } from '@framework/Hooks'
import { Operations } from '@framework/Operations'
import { Navigator } from '@framework/Navigator'
import { RenderEntity, TypeContext } from '@framework/Lines'
import { getToString } from '@framework/Signum.Entities'
import { AuthClient } from '../Signum.Authorization/AuthClient'
import { AppGrantsClient } from './AppGrantsClient'
import { AppGrantsMessage, AppOperation, GrantEntity, GrantOperation } from './Signum.Authorization.AppGrants'

/**
 * The consent page of the OAuth authorization endpoint (api/connect/authorize redirects here with the App's request).
 * Signs in if needed, shows the Grant (role, domains...) for the user to accept, and posts the decision back as a form,
 * so the browser follows the redirect to the App with the code.
 */
export default function AuthorizePage(): React.JSX.Element {
  const query = React.useMemo(() => QueryString.parse(window.location.search) as Record<string, string>, []);
  const user = AuthClient.currentUser();

  React.useEffect(() => {
    if (!user)
      AppContext.navigate("/auth/login?back=" + encodeURIComponent(window.location.pathname + window.location.search));
  }, []);

  const info = useAPI(() => user ? AppGrantsClient.API.authorizeInfo(query.client_id, query.redirect_uri) : Promise.resolve(undefined), []);

  const [grant, setGrant] = React.useState<GrantEntity>();

  React.useEffect(() => {
    if (!info)
      return;

    if (info.grant) {
      // The user already allowed this App: continue silently, unless the App asks to review it (prompt=consent), e.g. "Change access"
      if (query.prompt != "consent")
        submit("allow", info.grant.id);
      else
        Navigator.API.fetchEntityPack(info.grant).then(pack => setGrant(pack.entity));
      return;
    }

    Operations.API.constructFromLite(info.app, AppOperation.CreateGrant).then(pack => {
      if (!pack)
        return;

      if (info.skipConsent)
        allow(pack.entity);
      else
        setGrant(pack.entity);
    });
  }, [info]);

  async function allow(g: GrantEntity) {
    const pack = await Operations.API.executeEntity(g, GrantOperation.Save);
    submit("allow", pack.entity.id);
  }

  function submit(decision: "allow" | "deny", grantId?: number | string) {
    const form = document.createElement("form");
    form.method = "POST";
    form.action = AppContext.toAbsoluteUrl("/api/connect/authorize");

    function add(name: string, value: string) {
      const input = document.createElement("input");
      input.type = "hidden";
      input.name = name;
      input.value = value;
      form.appendChild(input);
    }

    Object.entries(query).forEach(([name, value]) => add(name, value));
    add("decision", decision);
    if (grantId != null)
      add("grant", String(grantId));
    add("signum_token", AuthClient.getAuthToken() ?? "");

    document.body.appendChild(form);
    form.submit();
  }

  const title = AppGrantsMessage._0RequestsAccess.niceToString().formatHtml(<strong className="text-primary">{info ? getToString(info.app) : "…"}</strong>);

  if (!info || !grant)
    return <div className="container mt-4"><h2>{title}</h2></div>;

  return (
    <div className="container mt-4" style={{ maxWidth: 720 }}>
      <h2 className="mb-4">{title}</h2>
      <RenderEntity ctx={TypeContext.root(grant)} extraProps={{ consent: true }} />
      <div className="mt-3 d-flex gap-2">
        <button className="btn btn-primary sf-allow" onClick={() => allow(grant)}>{AppGrantsMessage.Allow.niceToString()}</button>
        <button className="btn btn-secondary sf-deny" onClick={() => submit("deny")}>{AppGrantsMessage.Deny.niceToString()}</button>
      </div>
    </div>
  );
}
