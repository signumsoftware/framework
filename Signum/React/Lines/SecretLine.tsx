import * as React from 'react'
import { TypeContext } from '../TypeContext'
import { useForceUpdate } from '../Hooks'
import { SecretEmbedded, SecretMessage, SecretSource } from '../Signum.Security'
import { EnumLine } from './EnumLine'
import { FormGroup } from './FormGroup'
import { TextBoxLine, PasswordLine } from './TextBoxLine'

export interface SecretLineProps {
  ctx: TypeContext<SecretEmbedded>;
  label?: React.ReactNode;
  helpText?: React.ReactNode;
  /** The scope of the [SecretScope] attribute of the property, only to show the key that will be read. */
  scope?: string;
}

/**
 * Edits a SecretEmbedded in one row: where the secret comes from and, next to it, the optional key or the secret itself.
 * A secret in plain text is never sent by the server: the box is empty, and leaving it empty keeps the stored value.
 * It is shown in red, and can only be written if SecretLine.allowWritingUnsafePlainText.
 */
export function SecretLine(p: SecretLineProps): React.ReactElement {
  const ctx = p.ctx;
  const forceUpdate = useForceUpdate();
  /** hasUnsafeValue is a virtual property written by the server (SignumServer.ConfigureSecretEmbedded): the secret itself is never sent */
  const secret = ctx.value as SecretEmbedded & { hasUnsafeValue?: boolean };
  const plainText = secret.source == "UnsafePlainText";
  const sources: SecretSource[] = SecretLine.allowWritingUnsafePlainText || plainText ?
    ["ConfigurationKey", "VaultKey", "UnsafePlainText"] :
    ["ConfigurationKey", "VaultKey"];

  function handleSourceChange() {
    secret.key = null;
    secret.unsafeValue = null;
    secret.modified = true;
    forceUpdate();
  }

  const reference =
    plainText ? <span className="text-danger">{(SecretLine.allowWritingUnsafePlainText ? SecretMessage.StoredInPlainTextInTheDatabaseLeaveEmptyToKeepTheCurrentValue : SecretMessage.StoredInPlainTextInTheDatabaseChooseConfigurationOrAVaultToReplaceIt).niceToString()}</span> :
      p.scope == null ? undefined :
        secret.source == "ConfigurationKey" ? SecretMessage.ReadFromConfigurationKey0EnvironmentVariable1.niceToString(configurationKey(p.scope, secret.key, ":"), configurationKey(p.scope, secret.key, "__")) :
          SecretMessage.ReadFromVaultSecret0.niceToString(p.scope + (secret.key ? "-" + secret.key : ""));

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
            <PasswordLine ctx={ctx.subCtx(s => s.unsafeValue, { formGroupStyle: "None" })} readOnly={!SecretLine.allowWritingUnsafePlainText}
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
  export let allowWritingUnsafePlainText = false;
}
