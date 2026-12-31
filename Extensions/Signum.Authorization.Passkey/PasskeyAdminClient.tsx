import { RouteObject } from 'react-router'
import { Navigator, EntitySettings } from '@framework/Navigator'
import { PasskeyEntity } from './Signum.Authorization.Passkey'

/* Call it from MainAdmin.tsx. PasskeyClient stays without Navigator dependency for the public bundle. */
export namespace PasskeyAdminClient {

  export function start(options: { routes: RouteObject[] }): void {
    Navigator.addSettings(new EntitySettings(PasskeyEntity, e => import('./Templates/Passkey')));
  }
}
