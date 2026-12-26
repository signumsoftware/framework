import * as React from 'react'
import { TypeContext } from '../TypeContext'
import { useForceUpdate } from '../Hooks'
import { SecretEmbedded, SecretMessage, SecretSource } from '../Signum.Security'
import { EnumLine } from './EnumLine'
import { TextBoxLine, PasswordLine } from './TextBoxLine'

export interface SecretLineProps {
  ctx: TypeContext<SecretEmbedded>;
  label?: React.ReactNode;
  helpText?: React.ReactNode;
  /** The scope of the [SecretScope] attribute of the property, only to show the key that will be read. */
  scope?: string;
}

/**
 * Edits a SecretEmbedded: where the secret comes from and, depending on it, the optional instance name or the secret itself.
 * A secret in plain text is never sent by the server: the box is empty, and leaving it empty keeps the stored value.
 */
export function SecretLine(p: SecretLineProps): React.ReactElement {
  const ctx = p.ctx;
  const sources: SecretSource[] = SecretLine.allowWritingUnsafePlainText || ctx.value.source == "UnsafePlainText" ?
    ["ConfigurationKey", "VaultKey", "UnsafePlainText"] :
    ["ConfigurationKey", "VaultKey"];
  const forceUpdate = useForceUpdate();
  const secret = ctx.value;

  function handleSourceChange() {
    secret.value = null;
    secret.modified = true;
    forceUpdate();
  }

  const reference =
    p.scope == null || secret.source == "UnsafePlainText" ? undefined :
      secret.source == "ConfigurationKey" ? SecretMessage.ReadFromConfigurationKey0EnvironmentVariable1.niceToString(configurationKey(p.scope, secret.value, ":"), configurationKey(p.scope, secret.value, "__")) :
        SecretMessage.ReadFromVaultSecret0.niceToString(p.scope + (secret.value ? "-" + secret.value : ""));

  return (
    <div>
      <EnumLine ctx={ctx.subCtx(s => s.source)} label={p.label ?? ctx.niceName()} helpText={p.helpText} optionItems={sources} onChange={handleSourceChange} />
      {secret.source == "UnsafePlainText" ?
        <PasswordLine ctx={ctx.subCtx(s => s.value)} label={ctx.niceName()} readOnly={!SecretLine.allowWritingUnsafePlainText}
          helpText={SecretLine.allowWritingUnsafePlainText ? SecretMessage.StoredInTheDatabaseLeaveEmptyToKeepTheCurrentValue.niceToString() : SecretMessage.StoredInTheDatabase.niceToString()} /> :
        <TextBoxLine ctx={ctx.subCtx(s => s.value)} label={SecretMessage.Name.niceToString()} helpText={reference} onChange={forceUpdate} />
      }
    </div>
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
