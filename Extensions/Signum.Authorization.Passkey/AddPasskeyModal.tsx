import * as React from 'react'
import { Modal } from 'react-bootstrap'
import { FontAwesomeIcon } from '@fortawesome/react-fontawesome'
import { openModal, IModalProps } from '@framework/Modals'
import { JavascriptMessage } from '@framework/Signum.Entities'
import { ValidationError } from '@framework/Services'
import { LoginAuthMessage } from '../Signum.Authorization/Signum.Authorization'
import { PasskeyClient } from './PasskeyClient'
import { PasskeyMessage } from './Signum.Authorization.Passkey'

export type AddPasskeyResult = PasskeyClient.PasskeyTS | "dontAskAgain" | undefined;

export interface AddPasskeyModalOptions {
  /* The user the passkey is for: after a password login it is not the current user yet */
  userName: string;
  /* The user has a password, so it has to be confirmed */
  requiresPassword: boolean;
  /* Password just typed in the login page, so it is not asked again */
  knownPassword?: string;
  /* Shown after logging in with password, instead of on request of the user */
  suggestion?: boolean;
}

interface AddPasskeyModalProps extends IModalProps<AddPasskeyResult> {
  options: AddPasskeyModalOptions;
}

function AddPasskeyModal(p: AddPasskeyModalProps): React.ReactElement {

  const o = p.options;
  const askPassword = o.requiresPassword && o.knownPassword == null;

  const [show, setShow] = React.useState(true);
  const [busy, setBusy] = React.useState(false);
  const [name, setName] = React.useState(() => PasskeyClient.defaultName());
  const [password, setPassword] = React.useState("");
  const [passwordError, setPasswordError] = React.useState<string | undefined>(undefined);
  const [dontAskAgain, setDontAskAgain] = React.useState(false);
  const result = React.useRef<AddPasskeyResult>(undefined);

  const titleId = React.useId();
  const nameId = React.useId();
  const passwordId = React.useId();
  const dontAskId = React.useId();

  async function handleSubmit(e: React.FormEvent) {
    e.preventDefault();

    setPasswordError(undefined);
    setBusy(true);
    try {
      const passkey = await PasskeyClient.register(name, o.knownPassword ?? password);
      if (passkey) {
        result.current = passkey;
        setShow(false);
      }
    } catch (ex) {
      if (ex instanceof ValidationError && ex.modelState["password"])
        setPasswordError(ex.modelState["password"].join("\n"));
      else
        throw ex;
    } finally {
      setBusy(false);
    }
  }

  function handleCancel() {
    result.current = dontAskAgain ? "dontAskAgain" : undefined;
    setShow(false);
  }

  const disabled = busy || !name.trim() || name.length > 100 || (askPassword && !password);

  return (
    <Modal show={show} onExited={() => p.onExited!(result.current)} onHide={handleCancel} aria-labelledby={titleId}>
      <form onSubmit={handleSubmit}>
        <div className="modal-header">
          <h1 id={titleId} className="modal-title h5">
            <FontAwesomeIcon aria-hidden={true} icon="fingerprint" className="me-2" />
            {o.suggestion ? PasskeyMessage.SignInFasterNextTime.niceToString() : PasskeyMessage.AddAPasskey.niceToString()}
          </h1>
          <button type="button" className="btn-close" aria-label={JavascriptMessage.Close.niceToString()} onClick={handleCancel} />
        </div>
        <div className="modal-body">
          <p>
            {o.suggestion ? PasskeyMessage.AddAPasskeyFor0.niceToString(o.userName) + ". " + PasskeyMessage.DoYouWantToAddAPasskeyToThisDevice.niceToString() :
              PasskeyMessage.PasskeysLetYouSignInWithYourFingerprintFaceScreenLockOrASecurityKey.niceToString()}
          </p>
          <div className="mb-3">
            <label className="form-label" htmlFor={nameId}>{PasskeyMessage.NameOfThePasskey.niceToString()}</label>
            <input id={nameId} type="text" className="form-control sf-passkey-name" maxLength={100} value={name} disabled={busy}
              autoFocus={!askPassword} onChange={e => setName(e.currentTarget.value)} />
          </div>
          {askPassword &&
            <div className="mb-3">
              <label className="form-label" htmlFor={passwordId}>{PasskeyMessage.EnterTheCurrentPasswordOf0ToAddAPasskey.niceToString().formatHtml(<strong>{o.userName}</strong>)}</label>
              <input id={passwordId} type="password" className={"form-control sf-passkey-password" + (passwordError ? " is-invalid" : "")}
                autoComplete="current-password" placeholder={LoginAuthMessage.Password.niceToString()} value={password} disabled={busy}
                autoFocus onChange={e => setPassword(e.currentTarget.value)} />
            </div>}
          {passwordError && <p className="text-danger" role="alert">{passwordError}</p>}
          {o.suggestion &&
            <div className="form-check">
              <input id={dontAskId} type="checkbox" className="form-check-input" checked={dontAskAgain} disabled={busy}
                onChange={e => setDontAskAgain(e.currentTarget.checked)} />
              <label className="form-check-label" htmlFor={dontAskId}>{PasskeyMessage.DoNotAskAgainOnThisDevice.niceToString()}</label>
            </div>}
        </div>
        <div className="modal-footer">
          <button type="submit" className="btn btn-primary sf-entity-button sf-ok-button" disabled={disabled} aria-disabled={disabled}>
            {busy ? JavascriptMessage.loading.niceToString() : PasskeyMessage.AddAPasskey.niceToString()}
          </button>
          <button type="button" className="btn btn-tertiary sf-entity-button sf-close-button" disabled={busy} onClick={handleCancel}>
            {o.suggestion ? PasskeyMessage.NotNow.niceToString() : JavascriptMessage.cancel.niceToString()}
          </button>
        </div>
      </form>
    </Modal>
  );
}

namespace AddPasskeyModal {
  export function show(options: AddPasskeyModalOptions): Promise<AddPasskeyResult> {
    return openModal<AddPasskeyResult>(<AddPasskeyModal options={options} />);
  }
}

export default AddPasskeyModal;
