//////////////////////////////////
//Auto-generated. Do NOT modify!//
//////////////////////////////////

import { MessageKey, QueryKey, Type, EnumType, registerSymbol } from '../../Signum/React/Reflection'
import * as Entities from '../../Signum/React/Signum.Entities'
import * as Operations from '../../Signum/React/Signum.Operations'
import * as Authorization from '../Signum.Authorization/Signum.Authorization'


export const PasskeyEntity: Type<PasskeyEntity> = new Type<PasskeyEntity>("Passkey");
export interface PasskeyEntity extends Entities.Entity {
  Type: "Passkey";
  user: Entities.Lite<Authorization.UserEntity>;
  name: string;
  credentialId: string /*Byte[]*/;
  publicKey: string /*Byte[]*/;
  signCount: number;
  aaGuid: string /*Guid*/;
  transports: string | null;
  isBackupEligible: boolean;
  isBackedUp: boolean;
  creationDate: string /*DateTime*/;
  createdFromUserHostAddress: string | null;
  createdFromUserAgent: string | null;
  lastUsed: string /*DateTime*/ | null;
}

export namespace PasskeyMessage {
  export const SignInWithAPasskey: MessageKey = new MessageKey("PasskeyMessage", "SignInWithAPasskey");
  export const Passkeys: MessageKey = new MessageKey("PasskeyMessage", "Passkeys");
  export const Passkey: MessageKey = new MessageKey("PasskeyMessage", "Passkey");
  export const Created: MessageKey = new MessageKey("PasskeyMessage", "Created");
  export const LastUsed: MessageKey = new MessageKey("PasskeyMessage", "LastUsed");
  export const AddAPasskey: MessageKey = new MessageKey("PasskeyMessage", "AddAPasskey");
  export const PasskeysLetYouSignInWithYourFingerprintFaceScreenLockOrASecurityKey: MessageKey = new MessageKey("PasskeyMessage", "PasskeysLetYouSignInWithYourFingerprintFaceScreenLockOrASecurityKey");
  export const YouHaveNoPasskeysYet: MessageKey = new MessageKey("PasskeyMessage", "YouHaveNoPasskeysYet");
  export const NameOfThePasskey: MessageKey = new MessageKey("PasskeyMessage", "NameOfThePasskey");
  export const PasskeyOf0: MessageKey = new MessageKey("PasskeyMessage", "PasskeyOf0");
  export const ThePasskey0HasBeenAdded: MessageKey = new MessageKey("PasskeyMessage", "ThePasskey0HasBeenAdded");
  export const DoYouWantToRemoveThePasskey0: MessageKey = new MessageKey("PasskeyMessage", "DoYouWantToRemoveThePasskey0");
  export const NeverUsed: MessageKey = new MessageKey("PasskeyMessage", "NeverUsed");
  export const ThePasskeyIsNotValid: MessageKey = new MessageKey("PasskeyMessage", "ThePasskeyIsNotValid");
  export const ThisPasskeyIsNoLongerRegisteredHereRemoveItFromYourDeviceOrPasswordManager: MessageKey = new MessageKey("PasskeyMessage", "ThisPasskeyIsNoLongerRegisteredHereRemoveItFromYourDeviceOrPasswordManager");
  export const ThePasskeyRequestHasExpiredPleaseTryAgain: MessageKey = new MessageKey("PasskeyMessage", "ThePasskeyRequestHasExpiredPleaseTryAgain");
  export const TheUser0CanNotUsePasskeys: MessageKey = new MessageKey("PasskeyMessage", "TheUser0CanNotUsePasskeys");
  export const YouCanNotHaveMoreThan0Passkeys: MessageKey = new MessageKey("PasskeyMessage", "YouCanNotHaveMoreThan0Passkeys");
  export const ThisDeviceAlreadyHasAPasskeyForYourUser: MessageKey = new MessageKey("PasskeyMessage", "ThisDeviceAlreadyHasAPasskeyForYourUser");
  export const PasskeysAreNotSupportedByThisBrowser: MessageKey = new MessageKey("PasskeyMessage", "PasskeysAreNotSupportedByThisBrowser");
  export const AddAPasskeyFor0: MessageKey = new MessageKey("PasskeyMessage", "AddAPasskeyFor0");
  export const EnterTheCurrentPasswordOf0ToAddAPasskey: MessageKey = new MessageKey("PasskeyMessage", "EnterTheCurrentPasswordOf0ToAddAPasskey");
  export const SignInFasterNextTime: MessageKey = new MessageKey("PasskeyMessage", "SignInFasterNextTime");
  export const DoYouWantToAddAPasskeyToThisDevice: MessageKey = new MessageKey("PasskeyMessage", "DoYouWantToAddAPasskeyToThisDevice");
  export const NotNow: MessageKey = new MessageKey("PasskeyMessage", "NotNow");
  export const DoNotAskAgainOnThisDevice: MessageKey = new MessageKey("PasskeyMessage", "DoNotAskAgainOnThisDevice");
  export const ItCanBeSyncedToOtherDevicesLikeInAPasswordManager: MessageKey = new MessageKey("PasskeyMessage", "ItCanBeSyncedToOtherDevicesLikeInAPasswordManager");
  export const ACopyExistsRightNowOutsideTheDeviceWhereItWasCreated: MessageKey = new MessageKey("PasskeyMessage", "ACopyExistsRightNowOutsideTheDeviceWhereItWasCreated");
}

export namespace PasskeyOperation {
  export const Delete : Operations.DeleteSymbol<PasskeyEntity> = registerSymbol("Operation", "PasskeyOperation.Delete");
}

