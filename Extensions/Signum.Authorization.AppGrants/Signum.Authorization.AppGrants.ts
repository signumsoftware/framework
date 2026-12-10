//////////////////////////////////
//Auto-generated. Do NOT modify!//
//////////////////////////////////

import { MessageKey, QueryKey, Type, EnumType, registerSymbol } from '../../Signum/React/Reflection'
import * as Entities from '../../Signum/React/Signum.Entities'
import * as Operations from '../../Signum/React/Signum.Operations'
import * as Authorization from '../Signum.Authorization/Signum.Authorization'


export const AppEntity: Type<AppEntity> = new Type<AppEntity>("App");
export interface AppEntity extends Entities.Entity {
  Type: "App";
  name: string;
  description: string | null;
  clientId: string;
  state: AppState;
}

export namespace AppGrantsMessage {
  export const TheAccessOf0HasBeenRevoked: MessageKey = new MessageKey("AppGrantsMessage", "TheAccessOf0HasBeenRevoked");
  export const TheSessionOf0HasExpiredLogInAgain: MessageKey = new MessageKey("AppGrantsMessage", "TheSessionOf0HasExpiredLogInAgain");
  export const _0HasNoAccessToYourAccountYetGrantItInYourProfileUnderApps1: MessageKey = new MessageKey("AppGrantsMessage", "_0HasNoAccessToYourAccountYetGrantItInYourProfileUnderApps1");
  export const ThisEndpointIsNotAvailableToApps: MessageKey = new MessageKey("AppGrantsMessage", "ThisEndpointIsNotAvailableToApps");
  export const TheApp0IsSuspended: MessageKey = new MessageKey("AppGrantsMessage", "TheApp0IsSuspended");
}

export namespace AppOperation {
  export const Save : Operations.ExecuteSymbol<AppEntity> = registerSymbol("Operation", "AppOperation.Save");
  export const Suspend : Operations.ExecuteSymbol<AppEntity> = registerSymbol("Operation", "AppOperation.Suspend");
  export const Reactivate : Operations.ExecuteSymbol<AppEntity> = registerSymbol("Operation", "AppOperation.Reactivate");
  export const CreateGrant : Operations.ConstructSymbol_From<GrantEntity, AppEntity> = registerSymbol("Operation", "AppOperation.CreateGrant");
}

export const AppState: EnumType<AppState> = new EnumType<AppState>("AppState");
export type AppState =
  "Active" |
  "Suspended";

export const GrantEntity: Type<GrantEntity> = new Type<GrantEntity>("Grant");
export interface GrantEntity extends Entities.Entity {
  Type: "Grant";
  user: Entities.Lite<Authorization.UserEntity>;
  app: Entities.Lite<AppEntity>;
  state: GrantState;
  creationDate: string /*DateTime*/;
  lastLogin: string /*DateTime*/ | null;
}

export const GrantMixin: Type<GrantMixin> = new Type<GrantMixin>("GrantMixin");
export interface GrantMixin extends Entities.MixinEntity {
  Type: "GrantMixin";
  grant: Entities.Lite<GrantEntity> | null;
}

export namespace GrantOperation {
  export const Save : Operations.ExecuteSymbol<GrantEntity> = registerSymbol("Operation", "GrantOperation.Save");
  export const Revoke : Operations.ExecuteSymbol<GrantEntity> = registerSymbol("Operation", "GrantOperation.Revoke");
  export const Delete : Operations.DeleteSymbol<GrantEntity> = registerSymbol("Operation", "GrantOperation.Delete");
}

export const GrantState: EnumType<GrantState> = new EnumType<GrantState>("GrantState");
export type GrantState =
  "Active" |
  "Revoked";

