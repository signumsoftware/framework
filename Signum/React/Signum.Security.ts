//////////////////////////////////
//Auto-generated. Do NOT modify!//
//////////////////////////////////

import { MessageKey, QueryKey, Type, EnumType, registerSymbol } from './Reflection'
import * as Entities from './Signum.Entities'

export interface SecretEmbedded {
  /** Written by the server instead of unsafeValue, that is never sent. Sending false removes the stored secret. */
  hasUnsafeValue?: boolean;
}

export interface IUserEntity extends Entities.Entity {
}

export const SecretEmbedded: Type<SecretEmbedded> = new Type<SecretEmbedded>("SecretEmbedded");
export interface SecretEmbedded extends Entities.EmbeddedEntity {
  Type: "SecretEmbedded";
  source: SecretSource;
  key: string | null;
  unsafeValue: string | null;
}

export namespace SecretMessage {
  export const _0CanOnlyContainLettersDigitsUnderscoreAndHyphen: MessageKey = new MessageKey("SecretMessage", "_0CanOnlyContainLettersDigitsUnderscoreAndHyphen");
  export const ReadFromConfigurationKey0EnvironmentVariable1: MessageKey = new MessageKey("SecretMessage", "ReadFromConfigurationKey0EnvironmentVariable1");
  export const ReadFromVaultSecret0: MessageKey = new MessageKey("SecretMessage", "ReadFromVaultSecret0");
  export const WritingSecretsInPlainTextIsNotAllowed: MessageKey = new MessageKey("SecretMessage", "WritingSecretsInPlainTextIsNotAllowed");
  export const StoredInPlainTextInTheDatabaseLeaveEmptyToKeepTheCurrentValue: MessageKey = new MessageKey("SecretMessage", "StoredInPlainTextInTheDatabaseLeaveEmptyToKeepTheCurrentValue");
  export const StoredInPlainTextInTheDatabaseChooseConfigurationOrAVaultToReplaceIt: MessageKey = new MessageKey("SecretMessage", "StoredInPlainTextInTheDatabaseChooseConfigurationOrAVaultToReplaceIt");
  export const Name: MessageKey = new MessageKey("SecretMessage", "Name");
  export const NotSet: MessageKey = new MessageKey("SecretMessage", "NotSet");
  export const RemoveTheStoredSecret: MessageKey = new MessageKey("SecretMessage", "RemoveTheStoredSecret");
}

export const SecretSource: EnumType<SecretSource> = new EnumType<SecretSource>("SecretSource");
export type SecretSource =
  "UnsafePlainText" |
  "ConfigurationKey" |
  "VaultKey";

