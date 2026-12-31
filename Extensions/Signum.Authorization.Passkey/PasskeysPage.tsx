import * as React from 'react'
import { DateTime } from 'luxon'
import { FontAwesomeIcon } from '@fortawesome/react-fontawesome'
import * as AppContext from '@framework/AppContext'
import { useAPIWithReload } from '@framework/Hooks'
import { EntityControlMessage, getToString } from '@framework/Signum.Entities'
import MessageModal from '@framework/Modals/MessageModal'
import { Operations } from '@framework/Operations'
import { AuthClient } from '../Signum.Authorization/AuthClient'
import { PasskeyClient } from './PasskeyClient'
import AddPasskeyModal from './AddPasskeyModal'
import { PasskeyMessage } from './Signum.Authorization.Passkey'

export default function PasskeysPage(): React.JSX.Element {

  AppContext.useTitle(PasskeyMessage.Passkeys.niceToString());

  const user = AuthClient.currentUser();
  const [state, reload] = useAPIWithReload(() => user ? PasskeyClient.API.state() : Promise.resolve(undefined), [user?.id]);

  const passkeys = state?.passkeys;
  const supported = PasskeyClient.isSupported();

  async function handleAdd() {
    const passkey = await AddPasskeyModal.show({ userName: user.userName, requiresPassword: state!.requiresPassword });

    if (passkey && passkey != "dontAskAgain") {
      Operations.notifySuccess(PasskeyMessage.ThePasskey0HasBeenAdded.niceToString(passkey.name));
      reload();
    }
  }

  async function handleRemove(passkey: PasskeyClient.PasskeyTS) {
    const result = await MessageModal.show({
      title: PasskeyMessage.Passkey.niceToString(),
      message: PasskeyMessage.DoYouWantToRemoveThePasskey0.niceToString(passkey.name),
      buttons: "yes_no",
      icon: "warning",
      style: "warning",
    });

    if (result != "yes")
      return;

    await PasskeyClient.API.remove(passkey.passkey);
    if (state)
      await PasskeyClient.signalUnknownCredential(state.rpId, passkey.credentialId);
    reload();
  }

  return (
    <div className="container sf-passkeys-page">
      <div className="row">
        <div className="col-md-6 offset-md-3">
          <h1 className="sf-entity-title h2">{PasskeyMessage.Passkeys.niceToString()}</h1>
          <p>{PasskeyMessage.PasskeysLetYouSignInWithYourFingerprintFaceScreenLockOrASecurityKey.niceToString()}</p>

          {!supported &&
            <div className="alert alert-warning" role="alert">{PasskeyMessage.PasskeysAreNotSupportedByThisBrowser.niceToString()}</div>}

          {state && !state.canHavePasskey &&
            <div className="alert alert-warning" role="alert">{PasskeyMessage.TheUser0CanNotUsePasskeys.niceToString(getToString(user))}</div>}

          {state?.canHavePasskey && passkeys && passkeys.length == 0 &&
            <p className="text-muted">{PasskeyMessage.YouHaveNoPasskeysYet.niceToString()}</p>}

          {passkeys && passkeys.length > 0 &&
            <ul className="list-group mb-3">
              {passkeys.map(p =>
                <li key={p.passkey.id} className="list-group-item d-flex align-items-center">
                  <FontAwesomeIcon aria-hidden={true} icon="fingerprint" className="fa-fw me-3" />
                  <div className="flex-grow-1">
                    <strong>{p.name}</strong>
                    <div className="small text-muted">
                      {PasskeyMessage.Created.niceToString()}: {DateTime.fromISO(p.creationDate).toLocaleString(DateTime.DATE_MED)}{p.createdFromUserHostAddress && ` (${p.createdFromUserHostAddress})`}
                      {" · "}
                      {PasskeyMessage.LastUsed.niceToString()}: {p.lastUsed ? DateTime.fromISO(p.lastUsed).toRelative() : PasskeyMessage.NeverUsed.niceToString()}
                    </div>
                    {p.createdFromUserAgent && <div className="small text-muted text-break sf-passkey-user-agent">{p.createdFromUserAgent}</div>}
                  </div>
                  <button type="button" className="btn btn-sm btn-outline-danger sf-remove-passkey" title={EntityControlMessage.Remove.niceToString()} aria-label={EntityControlMessage.Remove.niceToString()} onClick={() => handleRemove(p)}>
                    <FontAwesomeIcon aria-hidden={true} icon="trash" />
                  </button>
                </li>)}
            </ul>}

          {supported && state?.canHavePasskey &&
            <button type="button" id="sf-add-passkey" className="btn btn-primary" onClick={handleAdd}>
              <FontAwesomeIcon aria-hidden={true} icon="plus" className="me-2" />
              {PasskeyMessage.AddAPasskey.niceToString()}
            </button>}
        </div>
      </div>
    </div>
  );
}
