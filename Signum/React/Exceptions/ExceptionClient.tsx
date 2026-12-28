import * as React from 'react'
import { RouteObject } from 'react-router'
import { Navigator, EntitySettings } from '../Navigator'
import { TypeContext } from '../TypeContext';
import { ExceptionEntity } from '../Signum.Basics';
import { BigStringEmbedded } from '../Signum.Entities';
import { SecretEmbedded } from '../Signum.Security';
import { AutoLine, EntityDetail, SecretLine, TextAreaLine } from '../Lines';

export namespace ExceptionClient {
  
  export function start(options: { routes: RouteObject[] }): void {
    Navigator.addSettings(new EntitySettings(ExceptionEntity, e => import('./Exception'), { allowWrapEntityLink: true }));
    //Also in an auto-generated form or an AutoLine a secret is edited with SecretLine, never with the default EntityDetail (plain text box)
    AutoLine.registerComponent(SecretEmbedded.typeName, (tr, pr) => p => p.ctx.value == null ? <EntityDetail {...p} /> : <SecretLine ctx={p.ctx} label={p.label} helpText={typeof p.helpText == "function" ? undefined : p.helpText} />);

    AutoLine.registerComponent(BigStringEmbedded.typeName, (tr, pr) => {
      if (tr.isCollection)
        return undefined;
  
      return ({ ctx, ...rest }) => <TextAreaLine ctx={(ctx as TypeContext<BigStringEmbedded>).subCtx(a => a.text)}  {...rest as any} readOnly />;
    });
  }
}
