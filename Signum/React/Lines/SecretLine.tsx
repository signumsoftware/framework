import * as React from 'react'
import { TypeContext } from '../TypeContext'
import { useForceUpdate } from '../Hooks'
import { SecretEmbedded, SecretMessage, SecretSource } from '../Signum.Security'
import { EnumLine } from './EnumLine'
import { FormGroup } from './FormGroup'
import { TextBoxLine, PasswordLine } from './TextBoxLine'
import { FontAwesomeIcon } from '@fortawesome/react-fontawesome'

export interface SecretLineProps {
  ctx: TypeContext<SecretEmbedded>;
  label?: React.ReactNode;
  helpText?: React.ReactNode;
}

/**
 * Edits a SecretEmbedded in one row: where the secret comes from and, next to it, the optional key or the secret itself.
 * A secret in plain text is never sent by the server: the box is empty, and leaving it empty keeps the stored value.
 * It is shown in red, and can only be written if SecretLine.Options.allowWritingUnsafePlainText.
 */
export function SecretLine(p: SecretLineProps): React.ReactElement {
  const ctx = p.ctx;
  const forceUpdate = useForceUpdate();
  const secret = ctx.value;
  const plainText = secret.source == "UnsafePlainText";
  /** The [SecretScope] of the property, sent by the server with the metadata: only to show the key that will be read */
  const scope = ctx.propertyRoute?.member?.secretScope;
  const sources: SecretSource[] = SecretLine.Options.allowWritingUnsafePlainText || plainText ?
    ["ConfigurationKey", "VaultKey", "UnsafePlainText"] :
    ["ConfigurationKey", "VaultKey"];

  function handleSourceChange() {
    secret.key = null;
    secret.unsafeValue = null;
    secret.modified = true;
    forceUpdate();
  }

  /** The server removes the stored secret when it receives hasUnsafeValue: false */
  function handleRemove() {
    secret.unsafeValue = null;
    secret.hasUnsafeValue = false;
    secret.modified = true;
    forceUpdate();
  }

  /** A typed value has to win over an earlier remove: the properties are read in order, and hasUnsafeValue comes last */
  function handleUnsafeValueChange() {
    if (secret.unsafeValue)
      secret.hasUnsafeValue = true;
    forceUpdate();
  }

  const reference =
    plainText ? <span className="text-danger">{(SecretLine.Options.allowWritingUnsafePlainText ? SecretMessage.StoredInPlainTextInTheDatabaseLeaveEmptyToKeepTheCurrentValue : SecretMessage.StoredInPlainTextInTheDatabaseChooseConfigurationOrAVaultToReplaceIt).niceToString()}</span> :
      scope == null ? undefined :
        secret.source == "ConfigurationKey" ? SecretMessage.ReadFromConfigurationKey0EnvironmentVariable1.niceToString(configurationKey(scope, secret.key, ":"), configurationKey(scope, secret.key, "__")) :
          SecretMessage.ReadFromVaultSecret0.niceToString(scope + (secret.key ? "-" + secret.key : ""));

  const helpText = p.helpText && reference ? <>{reference}<br />{p.helpText}</> : (reference ?? p.helpText);

  const sourceCtx = ctx.subCtx(s => s.source, { formGroupStyle: "None" });

  return (
    <FormGroup ctx={ctx} label={p.label ?? ctx.niceName()} helpText={helpText}>
      {() => <div className="row g-2">
        <div className="col-sm-4">
          <EnumLine ctx={sourceCtx} optionItems={sources} onChange={handleSourceChange} />
        </div>
        <div className="col-sm-8">
          {plainText ?
            <PasswordLine ctx={ctx.subCtx(s => s.unsafeValue, { formGroupStyle: "None" })} readOnly={!SecretLine.Options.allowWritingUnsafePlainText} onChange={handleUnsafeValueChange}
              extraButtons={() => secret.hasUnsafeValue && !ctx.readOnly ?
                <button type="button" className="btn input-group-text sf-line-button sf-remove" title={SecretMessage.RemoveTheStoredSecret.niceToString()} onClick={handleRemove}>
                  <FontAwesomeIcon icon="xmark" aria-hidden />
                </button> : undefined}
              valueHtmlAttributes={{ className: "border-danger text-danger", autoComplete: "new-password", placeholder: secret.hasUnsafeValue ? "••••••••" : SecretMessage.NotSet.niceToString() }} /> :
            <TextBoxLine ctx={ctx.subCtx(s => s.key, { formGroupStyle: "None" })} onChange={forceUpdate} valueHtmlAttributes={{ placeholder: SecretMessage.Name.niceToString() }} />
          }
        </div>
      </div>}
    </FormGroup>
  );
}

/** ":" is the separator in IConfiguration (appsettings, user secrets); "__" replaces it in an environment variable or App Service setting. */
function configurationKey(scope: string, name: string | null | undefined, separator: ":" | "__"): string {
  return ["Secrets", scope, ...(name ? [name] : [])].join(separator);
}

export namespace SecretLine {
  /** Has to match SecretLogic.AllowWritingUnsafePlainText in the server, that is who enforces it. Only for development. */
  export const Options = { allowWritingUnsafePlainText: false };
}
