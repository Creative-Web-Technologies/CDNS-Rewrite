import { createContext, useContext, useEffect } from 'react';

// Lets a page inject chrome into the shared PortalLayout header (its actions
// slot, and optionally an override title/subtitle). The layout owns the state;
// pages register on mount and clear on unmount.
//
// The context also carries two shared signals the layout owns:
//  • refreshUnread() — re-fetch the header bell's unread count now (e.g. after
//    the notifications page marks everything read on the same route).
//  • photoVersion / bumpPhotoVersion() — a cache-buster for the avatar image so
//    it reloads immediately after a profile photo upload/delete.
export const PortalChromeContext = createContext({
  setChrome: () => {},
  refreshUnread: () => {},
  photoVersion: 0,
  bumpPhotoVersion: () => {},
});

export function usePortalChrome(chrome) {
  const { setChrome } = useContext(PortalChromeContext);
  useEffect(() => {
    setChrome(chrome ?? {});
    return () => setChrome({});
    // Pages pass a stable description; re-run only if the setter identity changes.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [setChrome]);
}

// Shared portal signals for pages that need to nudge the layout chrome.
export function usePortalData() {
  const { refreshUnread, photoVersion, bumpPhotoVersion } = useContext(PortalChromeContext);
  return { refreshUnread, photoVersion, bumpPhotoVersion };
}
