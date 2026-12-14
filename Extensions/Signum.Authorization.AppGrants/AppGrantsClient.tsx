import * as React from 'react'
import { RouteObject } from 'react-router'
import { Navigator, EntitySettings } from '@framework/Navigator'
import { Operations, EntityOperationSettings } from '@framework/Operations'
import { ImportComponent } from '@framework/ImportComponent'
import { ajaxGet, ajaxPost } from '@framework/Services'
import { Lite } from '@framework/Signum.Entities'
import { AppEntity, GrantEntity, GrantOperation, AppOperation } from './Signum.Authorization.AppGrants'

export namespace AppGrantsClient {

  export function start(options: { routes: RouteObject[] }): void {
    Navigator.addSettings(new EntitySettings(AppEntity, e => import('./Templates/App')));
    Navigator.addSettings(new EntitySettings(GrantEntity, e => import('./Templates/Grant')));

    Operations.addSettings(new EntityOperationSettings(AppOperation.Suspend, { hideOnCanExecute: true }));
    Operations.addSettings(new EntityOperationSettings(AppOperation.Reactivate, { hideOnCanExecute: true }));
    Operations.addSettings(new EntityOperationSettings(GrantOperation.Revoke, { hideOnCanExecute: true, color: "danger" }));
    Operations.addSettings(new EntityOperationSettings(GrantOperation.Delete, { hideOnCanExecute: true }));

    options.routes.push({ path: "/appGrants/authorize", element: <ImportComponent onImport={() => import("./AuthorizePage")} /> });
  }

  export namespace API {
    export interface AuthorizeInfo {
      app: Lite<AppEntity>;
      description?: string;
      skipConsent: boolean;
      grant?: Lite<GrantEntity>;
    }

    export function authorizeInfo(clientId: string, redirectUri: string): Promise<AuthorizeInfo> {
      return ajaxGet({ url: "/api/appGrants/authorizeInfo?client_id=" + encodeURIComponent(clientId) + "&redirect_uri=" + encodeURIComponent(redirectUri) });
    }

    export function generateSecret(app: Lite<AppEntity>, description: string | null): Promise<string> {
      return ajaxPost({ url: "/api/appGrants/app/" + app.id + "/generateSecret" }, description);
    }
  }
}
