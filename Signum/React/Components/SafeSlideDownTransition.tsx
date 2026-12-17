import SlideDownTransition, { SlideDownTransitionProps } from 'react-widgets-up/SlideDownTransition';

/**
 * The popup transition of react-widgets-up (DatePicker, DropdownList, Combobox, Multiselect), without its
 * late callbacks after unmount.
 *
 * SlideDownTransition ends every phase with dom-helpers' transitionEnd, which registers a 'transitionend'
 * listener it never removes, and Transition only cancels the callback of the latest phase. So the listener
 * of the opening slide stays alive, and the 'transitionend' that dom-helpers emulates on a timer when the
 * popup closes calls it again. If the widget is unmounted by then (a calendar left open while navigating to
 * another page), handleEntered reads this.nodeRef.current, which is null: "Cannot read properties of null
 * (reading 'style')", shown as an error modal on the next page.
 *
 * Here every phase finishes once, and nothing touches the node once it is gone.
 *
 * Pass it as `popupTransition` to every react-widgets-up widget that opens a popup.
 */
export class SafeSlideDownTransition extends SlideDownTransition {
  constructor(props: SlideDownTransitionProps) {
    super(props);

    const baseTransitionEnd = this.handleTransitionEnd;
    this.handleTransitionEnd = (node, done) => {
      if (this.nodeRef.current?.firstChild == null)
        return;

      let finished = false;
      baseTransitionEnd(node, () => {
        if (finished)
          return;

        finished = true;
        done();
      });
    };

    const baseSetContainerHeight = this.setContainerHeight;
    this.setContainerHeight = () => {
      if (this.nodeRef.current)
        baseSetContainerHeight();
    };

    const baseClearContainerHeight = this.clearContainerHeight;
    this.clearContainerHeight = elem => {
      if (elem)
        baseClearContainerHeight(elem);
    };
  }
}
