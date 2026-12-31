//////////////////////////////////
//Auto-generated. Do NOT modify!//
//////////////////////////////////

import { MessageKey, QueryKey, Type, EnumType, registerSymbol } from '../../../Signum/React/Reflection'
import * as Entities from '../../../Signum/React/Signum.Entities'
import * as Authorization from '../Signum.Authorization'


export const LoginAttemptEntity: Type<LoginAttemptEntity> = new Type<LoginAttemptEntity>("LoginAttempt");
export interface LoginAttemptEntity extends Entities.Entity {
  Type: "LoginAttempt";
  date: string /*DateTime*/;
  type: LoginAttemptType;
  userName: string | null;
  user: Entities.Lite<Authorization.UserEntity> | null;
  result: LoginAttemptResult;
  userHostAddress: string | null;
  userAgent: string | null;
}

export const LoginAttemptResult: EnumType<LoginAttemptResult> = new EnumType<LoginAttemptResult>("LoginAttemptResult");
export type LoginAttemptResult =
  "Success" |
  "UnknownUser" |
  "NoLocalPassword" |
  "WrongPassword" |
  "UserLocked" |
  "InvalidCode" |
  "Delayed" |
  "Error";

export const LoginAttemptType: EnumType<LoginAttemptType> = new EnumType<LoginAttemptType>("LoginAttemptType");
export type LoginAttemptType =
  "Login" |
  "ResetPasswordRequest" |
  "ResetPasswordExecute" |
  "PasskeyLogin";

