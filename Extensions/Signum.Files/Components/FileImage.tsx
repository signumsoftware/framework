import * as React from 'react'
import { FileMessage, IFile, IFilePath } from "../Signum.Files";
import { configurations } from "./FileDownloader";
import { Entity, isLite, isModifiableEntity, Lite, ModifiableEntity } from '@framework/Signum.Entities';
import * as Services from '@framework/Services'
import { PropertyRoute } from '@framework/Lines';
import ErrorModal from '@framework/Modals/ErrorModal';

interface FileImageProps extends React.ImgHTMLAttributes<HTMLImageElement> {
  file?: IFile & ModifiableEntity | Lite<IFile & Entity> | null;
  placeholderSrc?: string
  ajaxOptions?: Omit<Services.AjaxOptions, "url">;
}

export function FileImage(p: FileImageProps): React.JSX.Element {

  var [objectUrl, setObjectUrl] = React.useState<string | undefined>(undefined);
  var [error, setError] = React.useState<unknown>(undefined);
  var { file, ajaxOptions, placeholderSrc, ...rest } = p;

  React.useEffect(() => {
    setError(undefined);
    var abandoned = false;
    if (file) {

      if (isModifiableEntity(file) && ((file as ModifiableEntity & IFilePath).fullWebPath || file.binaryFile))
        return;

      var url =
        isLite(file) ?
          configurations[file.EntityType].fileLiteUrl!(file) :
          configurations[file.Type].fileUrl!(file);

      Services.ajaxGetRaw({ url: url, cache: 'default' as RequestCache, ...ajaxOptions })
        .then(resp => resp.blob())
        .then(blob => { !abandoned && setObjectUrl(URL.createObjectURL(blob)); })
        .catch(e => { !abandoned && setError(e); }); // Shown when clicking the broken image, instead of an unsolicited error modal

    }
    return () => { abandoned = true; objectUrl && URL.revokeObjectURL(objectUrl) };
  }, [p.file]);

  if (error != null) {
    return (
      <img {...rest} alt={p.alt ?? FileMessage.FileImage.niceToString()}
        title={String(error).split("\n")[0]}
        style={{ ...rest.style, cursor: "pointer" }}
        onClick={e => { e.preventDefault(); e.stopPropagation(); ErrorModal.showErrorModal(error); }} />
    );
  }

  var src = !file ? placeholderSrc :
    isModifiableEntity(file) && (file as ModifiableEntity & IFilePath).fullWebPath ? (file as ModifiableEntity & IFilePath).fullWebPath :
      isModifiableEntity(file) && file.binaryFile ? "data:image/jpeg;base64," + file.binaryFile :
        objectUrl;

  return (
    <img {...rest} src={src!} alt={p.alt ?? FileMessage.FileImage.niceToString()} />
  );
}
