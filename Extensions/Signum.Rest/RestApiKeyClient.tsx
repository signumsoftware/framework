import * as React from 'react'
import { RouteObject } from 'react-router'
import { RestLogEntity, RestApiKeyEntity } from './Signum.Rest'
import { Navigator, EntitySettings } from "@framework/Navigator";
import { ajaxGet } from "@framework/Services";

// REST API keys: the editor only. A key is accepted in the X-ApiKey header, never in the URL, so there is no login from ?apiKey=
// in the address bar any more (registerAuthenticator / loginFromApiKey are gone).
export namespace RestApiKeyClient {

  export function start(options: { routes: RouteObject[] }): void {
    Navigator.addSettings(new EntitySettings(RestApiKeyEntity, e => import('./Templates/RestApiKey')));
  }
  
  export namespace API {
    export function generateRestApiKey(): Promise<string> {
      return ajaxGet({ url: "/api/restApiKey/generate" });
    }
  
    export function getCurrentRestApiKey(): Promise<string> {
      return ajaxGet({ url: "/api/restApiKey/current" });
    }
  }
}
