import * as React from "react";
import { RouteObject } from 'react-router'
import { NavDropdown } from "react-bootstrap";
import { FontAwesomeIcon } from "@fortawesome/react-fontawesome";
import { ImportComponent } from '@framework/ImportComponent'
import { ajaxGet, ajaxPost, ServiceError } from "@framework/Services";
import { JavascriptMessage, Lite } from "@framework/Signum.Entities";
import { LinkContainer } from "@framework/Components";
import { QueryString } from "@framework/QueryString";
import { AuthClient } from "../Signum.Authorization/AuthClient";
import { UserEntity } from "../Signum.Authorization/Signum.Authorization";
import * as Services from "@framework/Services";
import { PasskeyEntity, PasskeyMessage } from "./Signum.Authorization.Passkey";

export namespace PasskeyClient {

  let loginButtonRegistered = false;

  export const Options = {
    /* Should match PasskeyLogic.CanHavePasskey: users of an external provider sign in there */
    canHavePasskey: (user: UserEntity): boolean => user.externalId == null,
  };

  /* Call it from MainPublic.tsx inside reload(), after AuthClient.startPublic. No Navigator dependency.
   * suggestAfterPasswordLogin: after signing in with user name and password, users without passkeys are invited to add one (once per login, until they dismiss it). */
  export function startPublic(options: { routes: RouteObject[], loginButton?: boolean, suggestAfterPasswordLogin?: boolean }): void {

    AuthClient.LoginOptions.afterPasswordLogin = options.suggestAfterPasswordLogin ? suggestAfterPasswordLogin : null;

    options.routes.push({ path: "/auth/passkeys", element: <ImportComponent onImport={() => import("./PasskeysPage")} /> });

    if (options.loginButton != false && !loginButtonRegistered) {
      loginButtonRegistered = true;

      /* Only with the user name and password form: with an external provider (AzureAD, OpenID...) the login page stays simplified */
      const previous = AuthClient.LoginOptions.loginFormButtons;
      AuthClient.LoginOptions.loginFormButtons = ctx => <>
        <PasskeyLoginButton ctx={ctx} />
        {previous?.(ctx)}
      </>;
    }
  }

  export function isSupported(): boolean {
    return typeof PublicKeyCredential != "undefined" &&
      typeof PublicKeyCredential.parseCreationOptionsFromJSON == "function" &&
      typeof PublicKeyCredential.parseRequestOptionsFromJSON == "function";
  }

  function dismissedKey(userName: string): string {
    return `passkeySuggestionDismissed:${Services.SessionSharing.getAppName()}:${userName.toLowerCase()}`;
  }

  export async function suggestAfterPasswordLogin(lr: AuthClient.API.LoginResponse, request: AuthClient.API.LoginRequest): Promise<void> {

    if (!isSupported() || !Options.canHavePasskey(lr.userEntity))
      return;

    const key = dismissedKey(lr.userEntity.userName);
    if (localStorage.getItem(key))
      return;

    if (!(await PublicKeyCredential.isUserVerifyingPlatformAuthenticatorAvailable()))
      return;

    const state = await API.state();
    if (!state.canHavePasskey || state.passkeys.length > 0)
      return;

    const AddPasskeyModal = (await import("./AddPasskeyModal")).default;

    const result = await AddPasskeyModal.show({ suggestion: true, userName: lr.userEntity.userName, requiresPassword: state.requiresPassword, knownPassword: request.password });

    if (result == "dontAskAgain")
      localStorage.setItem(key, new Date().toISOString());
  }

  /* Returns undefined if the user cancels the browser dialog. Throws a ValidationError (modelState.password) if the password is wrong */
  export async function register(name?: string, password?: string): Promise<PasskeyTS | undefined> {
    const response = await API.registrationOptions({ password });

    const publicKey = PublicKeyCredential.parseCreationOptionsFromJSON(parseOptions(response.optionsJson));

    let credential: Credential | null;
    try {
      credential = await navigator.credentials.create({ publicKey });
    } catch (e) {
      if (e instanceof DOMException && e.name == "InvalidStateError")
        throw new Error(PasskeyMessage.ThisDeviceAlreadyHasAPasskeyForYourUser.niceToString());

      if (isCancel(e))
        return undefined;

      throw e;
    }

    if (credential == null)
      return undefined;

    try {
      return await API.register({
        credentialJson: JSON.stringify((credential as PublicKeyCredential).toJSON()),
        state: response.state,
        name: name
      });
    } catch (e) {
      /* The server did not keep it (PasskeyLogic.ValidatePasskey...), so it should not stay in the authenticator */
      if (e instanceof ServiceError)
        await signalUnknownCredential(publicKey.rp.id ?? window.location.hostname, credential.id);

      throw e;
    }
  }

  /* Returns undefined if the user cancels the browser dialog */
  export async function login(): Promise<AuthClient.API.LoginResponse | undefined> {
    const response = await API.loginOptions();

    const publicKey = PublicKeyCredential.parseRequestOptionsFromJSON(parseOptions(response.optionsJson));

    let credential: Credential | null;
    try {
      credential = await navigator.credentials.get({ publicKey });
    } catch (e) {
      if (isCancel(e))
        return undefined;

      throw e;
    }

    if (credential == null)
      return undefined;

    try {
      return await API.login({
        credentialJson: JSON.stringify((credential as PublicKeyCredential).toJSON()),
        state: response.state,
      });
    } catch (e) {
      if (e instanceof ServiceError && e.httpError.exceptionType == "Signum.Authorization.Passkey.UnknownPasskeyException")
        await signalUnknownCredential(publicKey.rpId ?? window.location.hostname, credential.id);

      throw e;
    }
  }

  /* Tells the authenticator that the server does not know this passkey (deleted, or the database was reset), so it stops offering it.
   * Not every browser or authenticator supports it: then nothing happens. */
  export async function signalUnknownCredential(rpId: string, credentialId: string): Promise<void> {
    const signal = (window.PublicKeyCredential as any)?.signalUnknownCredential as ((options: { rpId: string, credentialId: string }) => Promise<void>) | undefined;
    if (signal == null)
      return;

    try {
      await signal.call(window.PublicKeyCredential, { rpId, credentialId });
    } catch (e) {
      console.warn(e);
    }
  }

  function parseOptions(optionsJson: string): any {
    return JSON.parse(optionsJson, (key, value) => value === null ? undefined : value);
  }

  function isCancel(e: unknown): boolean {
    return e instanceof DOMException && (e.name == "NotAllowedError" || e.name == "AbortError");
  }

  export function defaultName(): string {
    const ua = navigator.userAgent;

    const browser =
      ua.includes("Edg/") ? "Edge" :
        ua.includes("Firefox/") ? "Firefox" :
          ua.includes("Chrome/") ? "Chrome" :
            ua.includes("Safari/") ? "Safari" : null;

    const system =
      /iPhone|iPad|iPod/.test(ua) ? "iOS" :
        ua.includes("Android") ? "Android" :
          ua.includes("Windows") ? "Windows" :
            ua.includes("Mac OS") ? "macOS" :
              ua.includes("Linux") ? "Linux" : null;

    return [browser, system].filter(a => a != null).join(" - ") || PasskeyMessage.Passkey.niceToString();
  }

  export namespace API {

    export function state(): Promise<PasskeyStateTS> {
      return ajaxGet({ url: "/api/passkey/state" });
    }

    export function registrationOptions(request: { password?: string }): Promise<PasskeyOptionsResponse> {
      return ajaxPost({ url: "/api/passkey/registrationOptions" }, request);
    }

    export function register(request: PasskeyRegisterRequest): Promise<PasskeyTS> {
      return ajaxPost({ url: "/api/passkey/register" }, request);
    }

    export function remove(passkey: Lite<PasskeyEntity>): Promise<void> {
      return ajaxPost({ url: "/api/passkey/remove" }, passkey);
    }

    export function loginOptions(): Promise<PasskeyOptionsResponse> {
      return ajaxPost({ url: "/api/passkey/loginOptions", avoidAuthToken: true }, undefined);
    }

    export function login(request: PasskeyLoginRequest): Promise<AuthClient.API.LoginResponse> {
      return ajaxPost({ url: "/api/passkey/login", avoidAuthToken: true }, request);
    }
  }

  export interface PasskeyOptionsResponse {
    optionsJson: string;
    state: string;
  }

  export interface PasskeyRegisterRequest {
    credentialJson: string;
    state: string;
    name?: string;
  }

  export interface PasskeyLoginRequest {
    credentialJson: string;
    state: string;
  }

  export interface PasskeyStateTS {
    canHavePasskey: boolean;
    requiresPassword: boolean;
    rpId: string;
    passkeys: PasskeyTS[];
  }

  export interface PasskeyTS {
    passkey: Lite<PasskeyEntity>;
    credentialId: string;
    name: string;
    creationDate: string;
    createdFromUserHostAddress: string | null;
    createdFromUserAgent: string | null;
    lastUsed: string | null;
    isBackedUp: boolean;
  }
}

export function PasskeyLoginButton(p: { ctx: AuthClient.LoginContext }): React.JSX.Element | null {

  const [error, setError] = React.useState<string | undefined>(undefined);

  if (!PasskeyClient.isSupported())
    return null;

  async function handleClick() {
    setError(undefined);
    p.ctx.setLoading("passkey");
    try {
      const lr = await PasskeyClient.login();
      if (lr == null) {
        p.ctx.setLoading(undefined);
        return;
      }

      AuthClient.setAuthToken(lr.token, lr.authenticationType);
      AuthClient.setCurrentUser(lr.userEntity);
      AuthClient.Options.onLogin(QueryString.parse(window.location.search).back);
    } catch (e) {
      p.ctx.setLoading(undefined);
      if (e instanceof ServiceError)
        setError(e.httpError.exceptionMessage ?? PasskeyMessage.ThePasskeyIsNotValid.niceToString());
      else
        throw e;
    }
  }

  return (
    <div className="row mt-2">
      <div className="col-md-6 offset-md-3">
        <button type="button" id="sf-login-passkey" className="btn btn-outline-primary w-100" disabled={p.ctx.loading != null} onClick={handleClick}>
          <FontAwesomeIcon aria-hidden={true} icon={p.ctx.loading == "passkey" ? "gear" : "fingerprint"} spin={p.ctx.loading == "passkey"} className="me-2" />
          {p.ctx.loading == "passkey" ? JavascriptMessage.loading.niceToString() : PasskeyMessage.SignInWithAPasskey.niceToString()}
        </button>
        {error && <div className="text-danger mt-1" role="alert">{error}</div>}
      </div>
    </div>
  );
}

/* Use it in extraMenuItems of LoginDropdown */
export function PasskeyMenuItem(): React.JSX.Element | null {

  const user = AuthClient.currentUser();

  if (!PasskeyClient.isSupported() || user == null || !PasskeyClient.Options.canHavePasskey(user))
    return null;

  return (
    <LinkContainer to="/auth/passkeys">
      <NavDropdown.Item id="sf-auth-passkeys">
        <FontAwesomeIcon aria-hidden={true} icon="fingerprint" className="fa-fw me-2" />{" "}
        {PasskeyMessage.Passkeys.niceToString()}
      </NavDropdown.Item>
    </LinkContainer>
  );
}
