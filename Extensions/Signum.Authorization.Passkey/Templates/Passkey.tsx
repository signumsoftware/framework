import * as React from 'react'
import { AutoLine, CheckboxLine, EntityLine, TypeContext } from '@framework/Lines'
import { PasskeyEntity, PasskeyMessage } from '../Signum.Authorization.Passkey'

/* Nothing to edit: a passkey can only be added by its user (PasskeysPage) and deleted.
 * credentialId and publicKey are not shown: binary, and of no use for a person. */
export default function Passkey(p: { ctx: TypeContext<PasskeyEntity> }): React.JSX.Element {

  const ctx = p.ctx.subCtx({ readOnly: true, labelColumns: { sm: 4 } });
  const ctx2 = ctx.subCtx({ labelColumns: { sm: 2 } });

  return (
    <div>
      <div className="row">
        <div className="col-sm-6">
          <EntityLine ctx={ctx.subCtx(e => e.user)} />
          <AutoLine ctx={ctx.subCtx(e => e.name)} />
          <AutoLine ctx={ctx.subCtx(e => e.lastUsed)} />
          <AutoLine ctx={ctx.subCtx(e => e.signCount)} />
        </div>
        <div className="col-sm-6">
          <AutoLine ctx={ctx.subCtx(e => e.aaGuid)} />
          <AutoLine ctx={ctx.subCtx(e => e.transports)} />
          <div className="row">
            <div className="offset-sm-4 col-sm-8">
              <CheckboxLine ctx={ctx.subCtx(e => e.isBackupEligible)} inlineCheckbox="block"
                helpText={PasskeyMessage.ItCanBeSyncedToOtherDevicesLikeInAPasswordManager.niceToString()} />
              <CheckboxLine ctx={ctx.subCtx(e => e.isBackedUp)} inlineCheckbox="block"
                helpText={PasskeyMessage.ACopyExistsRightNowOutsideTheDeviceWhereItWasCreated.niceToString()} />
            </div>
          </div>
        </div>
      </div>
      <div className="mt-4">
        <div className="row">
          <div className="col-sm-6">
            <AutoLine ctx={ctx.subCtx(e => e.creationDate)} />
          </div>
          <div className="col-sm-6">
            <AutoLine ctx={ctx.subCtx(e => e.createdFromUserHostAddress)} />
          </div>
        </div>
        <AutoLine ctx={ctx2.subCtx(e => e.createdFromUserAgent)} />
      </div>
    </div>
  );
}
