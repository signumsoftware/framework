import * as React from 'react'
import { TypeContext } from '../TypeContext'
import { useForceUpdate } from '../Hooks'
import { SecretEmbedded, SecretMessage } from '../Signum.Security'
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
 * Edits a SecretEmbedded in one row: where the secret comes from and, next to it, the optional instance name or the secret itself.
 * A secret in plain text is not protected (it is an ordinary column), so it is shown in red with a warning.
 */
export function SecretLine(p: SecretLineProps): React.ReactElement {
  const ctx = p.ctx;
  const forceUpdate = useForceUpdate();
  const secret = ctx.value;
  const plainText = secret.source == "UnsafePlainText";

  function handleSourceChange() {
    secret.value = null;
    secret.modified = true;
    forceUpdate();
  }

  const reference =
    plainText ? <span className="text-danger">{SecretMessage.StoredInPlainTextInTheDatabaseAnyoneWhoCanReadThisEntityCanReadIt.niceToString()}</span> :
      p.scope == null ? undefined :
        secret.source == "ConfigurationKey" ? SecretMessage.ReadFromConfigurationKey0EnvironmentVariable1.niceToString(configurationKey(p.scope, secret.value, ":"), configurationKey(p.scope, secret.value, "__")) :
          SecretMessage.ReadFromVaultSecret0.niceToString(p.scope + (secret.value ? "-" + secret.value : ""));

  const helpText = p.helpText && reference ? <>{reference}<br />{p.helpText}</> : (reference ?? p.helpText);

  const sourceCtx = ctx.subCtx(s => s.source, { formGroupStyle: "None" });
  const valueCtx = ctx.subCtx(s => s.value, { formGroupStyle: "None" });

  return (
    <FormGroup ctx={ctx} label={p.label ?? ctx.niceName()} helpText={helpText}>
      {() => <div className="row g-2">
        <div className="col-sm-4">
          <EnumLine ctx={sourceCtx} onChange={handleSourceChange} />
        </div>
        <div className="col-sm-8">
          {plainText ?
            <PasswordLine ctx={valueCtx} onChange={forceUpdate} valueHtmlAttributes={{ className: "border-danger text-danger", autoComplete: "new-password" }} /> :
            <TextBoxLine ctx={valueCtx} onChange={forceUpdate} valueHtmlAttributes={{ placeholder: SecretMessage.Name.niceToString() }} />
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
