import * as React from 'react'
import { classes, Dic } from '../Globals'
import { mlistItemContext, TypeContext } from '../TypeContext'
import { getTypeInfo } from '../Reflection'
import { genericMemo, LineBaseController, LineBaseProps, useController } from '../Lines/LineBase'
import { MList, newMListElement } from '../Signum.Entities'
import { getTimeMachineCheckboxIcon, getTimeMachineIcon } from './TimeMachineIcon'
import { GroupHeader, HeaderType } from './GroupHeader'
import { JSX } from 'react'

export interface EnumCheckboxListProps<V extends string> extends LineBaseProps<MList<V>> {
  data?: V[];
  columnCount?: number;
  columnWidth?: number;
  avoidFieldSet?: boolean | HeaderType;
  elementsHtmlAttributes?: React.HTMLAttributes<HTMLDivElement>;
  /** Rendered under an option while it is checked, outside its label. */
  onRenderFollowUp?: (val: V) => React.ReactNode;
  ref?: React.Ref<EnumCheckboxListController<V>>
}

export class EnumCheckboxListController<V extends string> extends LineBaseController<EnumCheckboxListProps<V>, MList<V>> {

  override getDefaultProps(p: EnumCheckboxListProps<V>): void {
    super.getDefaultProps(p);
    p.columnWidth = 200;
    if (p.type) {
      const ti = getTypeInfo(p.type.name);
      p.data = Dic.getKeys(ti.members) as V[];
    }
  }

  handleOnChange = (event: React.ChangeEvent<HTMLInputElement>, val: V): void => {

    var list = this.props.ctx.value;
    var toRemove = list.filter(mle => mle.element == val)

    if (toRemove.length) {
      toRemove.forEach(mle => list.remove(mle));
      this.setValue(list);
    }
    else {
      list.push(newMListElement(val));
      this.setValue(list);
    }
  }

}

export const EnumCheckboxList: <V extends string>(props: EnumCheckboxListProps<V>) => React.ReactNode | null =
  genericMemo(function EnumCheckboxList<V extends string>(props: EnumCheckboxListProps<V>) {
    const c = useController<EnumCheckboxListController<V>, EnumCheckboxListProps<V>, MList<V>>(EnumCheckboxListController, props);
    const p = c.props;
    const baseId = React.useId();

    if (c.isHidden)
      return null;

    //The list as a whole can be required, not each one of the options.
    var groupAriaAtts = p.ctx.readOnly ? c.baseAriaAttributes() : c.extendedAriaAttributes();
    const isRequired = p.ctx.propertyRoute?.member?.required && !groupAriaAtts['aria-readonly'];
    const label = p.label == null ? p.label :
      <>{p.label}{isRequired && <span aria-hidden="true" className="required-indicator">*</span>}</>;

    return (
      <GroupHeader className={classes("sf-checkbox-list", c.getErrorClass("border"))}
        ctx={p.ctx}
        label={label}
        labelIcon={p.labelIcon}
        avoidFieldSet={p.avoidFieldSet}
        role="group"
        ariaAttributes={groupAriaAtts}
        buttons={undefined}
        htmlAttributes={{ ...c.baseHtmlAttributes(), ...p.formGroupHtmlAttributes, ...c.errorAttributes() }} >
        {renderContent()}
      </GroupHeader >
    );

    function renderContent() {
      if (p.data == null)
        return null;

      var data = [...p.data];

      p.ctx.value.forEach(mle => {
        if (!data.some(d => d == mle.element))
          data.insertAt(0, mle.element)
      });

      const ti = getTypeInfo(p.type!.name);

      var listCtx = mlistItemContext(p.ctx);

      return (
        <div {...p.elementsHtmlAttributes}
          className={classes("sf-checkbox-elements", c.mandatoryClass, p.elementsHtmlAttributes?.className)}
          style={{ ...p.elementsHtmlAttributes?.style, ...getColumnStyle() }}>
          {data.map((val, i) => {
            //Not useId: the number of options changes when a value outside of data is unchecked.
            var controlId = baseId + "-" + val;
            var ectx = listCtx.firstOrNull(ec => ec.value == val);
            var oldCtx = p.ctx.previousVersion == null || p.ctx.previousVersion.value == null ? null :
              listCtx.firstOrNull(el => el.previousVersion?.value == val);
            var checked = p.ctx.value.some(mle => mle.element == val);
            var followUp = checked ? p.onRenderFollowUp?.(val) : undefined;

            var label = (
              <label className={p.onRenderFollowUp ? undefined : "sf-checkbox-element"} key={val} htmlFor={controlId}>
                {getTimeMachineCheckboxIcon({ newCtx: ectx, oldCtx: oldCtx, type: ti })}
                <input type="checkbox"
                  id={controlId}
                  className="form-check-input"
                  checked={checked}
                  disabled={p.ctx.readOnly}
                  name={val}
                  onChange={e => c.handleOnChange(e, val)} />
                &nbsp;
                <span>{ti.members[val].niceName}</span>
              </label>
            );

            if (!p.onRenderFollowUp)
              return label;

            //The follow-up has controls of its own, so it can not go inside the label. The div is there for
            //every option, checked or not, so that checking one does not remount its checkbox.
            return (
              <div className="sf-checkbox-element" key={val}>
                {label}
                {followUp}
              </div>
            );
          })}
        </div>
      );
    }

    function getColumnStyle(): React.CSSProperties | undefined {

      if (p.columnCount && p.columnWidth)
        return {
          columns: `${p.columnCount} ${p.columnWidth}px`,
        };

      if (p.columnCount)
        return {
          columnCount: p.columnCount,
        };

      if (p.columnWidth)
        return {
          columnWidth: p.columnWidth,
        };

      return undefined;
    }
  });
