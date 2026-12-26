//////////////////////////////////
//Auto-generated. Do NOT modify!//
//////////////////////////////////

import { MessageKey, QueryKey, Type, EnumType, registerSymbol } from './Reflection'
import * as Entities from './Signum.Entities'


export interface IUserEntity extends Entities.Entity {
}

export const SecretEmbedded: Type<SecretEmbedded> = new Type<SecretEmbedded>("SecretEmbedded");
export interface SecretEmbedded extends Entities.EmbeddedEntity {
  Type: "SecretEmbedded";
  source: SecretSource;
  value: string | null;
}

export namespace SecretMessage {
  export const WritingSecretsInPlainTextIsNotAllowed: MessageKey = new MessageKey("SecretMessage", "WritingSecretsInPlainTextIsNotAllowed");
  export const _0CanOnlyContainLettersDigitsUnderscoreAndHyphen: MessageKey = new MessageKey("SecretMessage", "_0CanOnlyContainLettersDigitsUnderscoreAndHyphen");
  export const ReadFromConfigurationKey0EnvironmentVariable1: MessageKey = new MessageKey("SecretMessage", "ReadFromConfigurationKey0EnvironmentVariable1");
  export const ReadFromVaultSecret0: MessageKey = new MessageKey("SecretMessage", "ReadFromVaultSecret0");
  export const StoredInTheDatabaseLeaveEmptyToKeepTheCurrentValue: MessageKey = new MessageKey("SecretMessage", "StoredInTheDatabaseLeaveEmptyToKeepTheCurrentValue");
  export const StoredInTheDatabase: MessageKey = new MessageKey("SecretMessage", "StoredInTheDatabase");
  export const Name: MessageKey = new MessageKey("SecretMessage", "Name");
}

export const SecretSource: EnumType<SecretSource> = new EnumType<SecretSource>("SecretSource");
export type SecretSource =
  "UnsafePlainText" |
  "ConfigurationKey" |
  "VaultKey";

