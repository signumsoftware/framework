import React, { useEffect, useState } from "react";
import { UserEntity } from "../Signum.Authorization";
import { FontAwesomeIcon } from '@fortawesome/react-fontawesome';
import './ProfilePhoto.css'
import { getToString, Lite, liteKey, toLite } from "@framework/Signum.Entities";
import UserCircle from "./UserCircle";
import * as UserCircles from "./UserCircle";
import { Dic, classes, isPromise } from "@framework/Globals";
import { useAPI } from "@framework/Hooks";

export var urlProviders: ((u: UserEntity | Lite<UserEntity>, size: number) => string | Promise<string | null> | null)[] = [];

export function clearCache(): void {
  Dic.clear(urlCache);
  urlCache = {};
}

export default function ProfilePhoto(p: { user: UserEntity, size: number }): React.JSX.Element {
  const [imageError, setImageError] = useState(false);
  let url = useCachedUrl(p.user, p.size!);

  useEffect(() => {
    setImageError(false);
  }, [url]);

  if (imageError)
    url = null;

  var color = p.user.isNew ? "gray" : UserCircles.Options.getUserColor(toLite(p.user));

  var iconSize = p.size >= 250 ? "10x" : `${Math.ceil(p.size / 25)}x`;
  return (
    <div className="user-profile-photo align-items-center d-flex justify-content-center" style={{ width: `${p.size}px`, height: `${p.size}px`, borderColor: !url ? color : undefined }}>
      {!url ? <FontAwesomeIcon role="img" icon="user" size={iconSize as any} color={color} /> :
        <img src={url} style={{ maxWidth: `${p.size - 3}px`, maxHeight: `${p.size - 3}px` }} alt={getToString(p.user)} onError={() => setImageError(true)} title={getToString(p.user)} />}
    </div>
  );
}

/** decorative: the user's name is shown next to the photo, so the photo is hidden from assistive technology
 * instead of naming the same user a second time. */
export function SmallProfilePhoto(p: { user: Lite<UserEntity>, size?: number, className?: string, fallback?: React.ReactNode, decorative?: boolean }): React.JSX.Element {
  // The url that loaded / failed, not a boolean: comparing against the current url resets both by
  // itself when the user changes, with no frame showing the previous user's state.
  const [loadedUrl, setLoadedUrl] = useState<string | null>(null);
  const [errorUrl, setErrorUrl] = useState<string | null>(null);
  const size = p.size ?? 22;

  const url = useCachedUrl(p.user, size!);

  const hasImage = url != null && errorUrl != url;
  const loaded = hasImage && loadedUrl == url;

  // A <span>, not a <div>: this sits beside the user's name inside the inline <span> that renderLite
  // returns, and a div is not allowed there. The class makes it an inline-flex box, so it keeps the
  // layout it had both as a flex item and inline next to text.
  return (
    // Fixed box and fixed image size: the space is reserved before the url resolves and while the image
    // downloads, so the neighbours do not move when the initials are swapped for the photo.
    <span className={classes("small-user-profile-photo", p.className)} style={{ width: `${size}px`, height: `${size}px` }} aria-hidden={p.decorative ? true : undefined}>
      {/* The initials stay until the photo has really loaded; meanwhile the image downloads hidden. */}
      {!loaded && (p.fallback ?? <UserCircle user={p.user} />)}
      {hasImage && <img key={url} src={url} width={size} height={size} alt={getToString(p.user)}
        style={loaded ? undefined : { display: "none" }}
        onLoad={() => setLoadedUrl(url)} onError={() => setErrorUrl(url)} title={getToString(p.user)} />}
    </span>
  );
}

function useCachedUrl(user: UserEntity | Lite<UserEntity>, size: number): string | null | undefined {

  var url = useAPI(() => {

    const val = !user.id ? getFirstUrl(user, size) : getCachedFirstUrl(user, size);

    return val;
  }, [user.id]);

  return url
}

var urlCache: { [userKeyPlusSize: string]: Promise<string | null> | string | null } = { };
function getCachedFirstUrl(user: Lite<UserEntity> | UserEntity, size: number) {
  return urlCache[liteKey(UserEntity.isLite(user) ? user : toLite(user)) + ":" + size] ??= getFirstUrl(user, size);
}

function getFirstUrl(user: Lite<UserEntity> | UserEntity, size: number): Promise<string | null> | string | null {
  return urlProviders.map(f => f(user, size)).notNull().firstOrNull();
}

