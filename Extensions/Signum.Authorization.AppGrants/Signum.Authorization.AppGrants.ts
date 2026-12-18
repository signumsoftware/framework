//////////////////////////////////
//Auto-generated. Do NOT modify!//
//////////////////////////////////

import { MessageKey, QueryKey, Type, EnumType, registerSymbol } from '../../Signum/React/Reflection'
import * as Entities from '../../Signum/React/Signum.Entities'
import * as Operations from '../../Signum/React/Signum.Operations'
import * as Authorization from '../Signum.Authorization/Signum.Authorization'


export const AppClientSecretEmbedded: Type<AppClientSecretEmbedded> = new Type<AppClientSecretEmbedded>("AppClientSecretEmbedded");
export interface AppClientSecretEmbedded extends Entities.EmbeddedEntity {
  Type: "AppClientSecretEmbedded";
  hash: string;
  description: string | null;
  creationDate: string /*DateTime*/;
  expiresAt: string /*DateTime*/ | null;
}

export const AppClientType: EnumType<AppClientType> = new EnumType<AppClientType>("AppClientType");
export type AppClientType =
  "Public" |
  "Confidential";

export const AppEntity: Type<AppEntity> = new Type<AppEntity>("App");
export interface AppEntity extends Entities.Entity {
  Type: "App";
  name: string;
  description: string | null;
  clientId: string;
  clientType: AppClientType;
  origin: AppOrigin;
  clientSecrets: Entities.MList<AppClientSecretEmbedded>;
  redirectUrls: Entities.MList<string>;
  skipConsent: boolean;
  state: AppState;
}

export namespace AppGrantsMessage {
  export const TheAccessOf0HasBeenRevoked: MessageKey = new MessageKey("AppGrantsMessage", "TheAccessOf0HasBeenRevoked");
  export const TheSessionOf0HasExpiredLogInAgain: MessageKey = new MessageKey("AppGrantsMessage", "TheSessionOf0HasExpiredLogInAgain");
  export const ThisEndpointIsNotAvailableToApps: MessageKey = new MessageKey("AppGrantsMessage", "ThisEndpointIsNotAvailableToApps");
  export const TheApp0IsSuspended: MessageKey = new MessageKey("AppGrantsMessage", "TheApp0IsSuspended");
  export const _0IsNotAValidRedirectUrl: MessageKey = new MessageKey("AppGrantsMessage", "_0IsNotAValidRedirectUrl");
  export const PublicAppsHaveNoSecrets: MessageKey = new MessageKey("AppGrantsMessage", "PublicAppsHaveNoSecrets");
  export const _0RequestsAccess: MessageKey = new MessageKey("AppGrantsMessage", "_0RequestsAccess");
  export const OnlyTo0: MessageKey = new MessageKey("AppGrantsMessage", "OnlyTo0");
  export const IdentifiedBy0: MessageKey = new MessageKey("AppGrantsMessage", "IdentifiedBy0");
  export const TheApp0IsWaitingForAnAdministratorToApproveIt: MessageKey = new MessageKey("AppGrantsMessage", "TheApp0IsWaitingForAnAdministratorToApproveIt");
  export const Return: MessageKey = new MessageKey("AppGrantsMessage", "Return");
  export const Allow: MessageKey = new MessageKey("AppGrantsMessage", "Allow");
  export const Deny: MessageKey = new MessageKey("AppGrantsMessage", "Deny");
  export const GenerateSecret: MessageKey = new MessageKey("AppGrantsMessage", "GenerateSecret");
  export const OAuthClient: MessageKey = new MessageKey("AppGrantsMessage", "OAuthClient");
  export const Access: MessageKey = new MessageKey("AppGrantsMessage", "Access");
  export const CopyThisSecretNowItWillNotBeShownAgain: MessageKey = new MessageKey("AppGrantsMessage", "CopyThisSecretNowItWillNotBeShownAgain");
}

export namespace AppOperation {
  export const Save : Operations.ExecuteSymbol<AppEntity> = registerSymbol("Operation", "AppOperation.Save");
  export const Suspend : Operations.ExecuteSymbol<AppEntity> = registerSymbol("Operation", "AppOperation.Suspend");
  export const Reactivate : Operations.ExecuteSymbol<AppEntity> = registerSymbol("Operation", "AppOperation.Reactivate");
  export const Approve : Operations.ExecuteSymbol<AppEntity> = registerSymbol("Operation", "AppOperation.Approve");
  export const CreateGrant : Operations.ConstructSymbol_From<GrantEntity, AppEntity> = registerSymbol("Operation", "AppOperation.CreateGrant");
}

export const AppOrigin: EnumType<AppOrigin> = new EnumType<AppOrigin>("AppOrigin");
export type AppOrigin =
  "Registered" |
  "Metadata";

export const AppState: EnumType<AppState> = new EnumType<AppState>("AppState");
export type AppState =
  "Active" |
  "Suspended" |
  "PendingApproval";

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

export const UsedAuthorizationCodeEntity: Type<UsedAuthorizationCodeEntity> = new Type<UsedAuthorizationCodeEntity>("UsedAuthorizationCode");
export interface UsedAuthorizationCodeEntity extends Entities.Entity {
  Type: "UsedAuthorizationCode";
  codeId: string;
  usedOn: string /*DateTime*/;
}

