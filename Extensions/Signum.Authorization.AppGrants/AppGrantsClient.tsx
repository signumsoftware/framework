import { RouteObject } from 'react-router'
import { Navigator, EntitySettings } from '@framework/Navigator'
import { Operations, EntityOperationSettings } from '@framework/Operations'
import { AppEntity, GrantEntity, GrantOperation, AppOperation } from './Signum.Authorization.AppGrants'

export namespace AppGrantsClient {

  export function start(options: { routes: RouteObject[] }): void {
    Navigator.addSettings(new EntitySettings(AppEntity, e => import('./Templates/App')));
    Navigator.addSettings(new EntitySettings(GrantEntity, e => import('./Templates/Grant')));

    Operations.addSettings(new EntityOperationSettings(AppOperation.Suspend, { hideOnCanExecute: true }));
    Operations.addSettings(new EntityOperationSettings(AppOperation.Reactivate, { hideOnCanExecute: true }));
    Operations.addSettings(new EntityOperationSettings(GrantOperation.Revoke, { hideOnCanExecute: true, color: "danger" }));
    Operations.addSettings(new EntityOperationSettings(GrantOperation.Delete, { hideOnCanExecute: true }));
  }
}
