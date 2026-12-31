import * as React from 'react'
import * as AppContext from '@framework/AppContext'
import { LinkButton } from '@framework/Basics/LinkButton'
import CopyButton from '@framework/Components/CopyButton'
import MessageModal from '@framework/Modals/MessageModal'
import { McpMessage } from './Signum.Agent'

// A navbar link to the application's MCP server (AgentMcpServer): its address, to paste into an MCP client (Claude, VS Code, Cursor…).
// A plain URL with nothing secret in it: the client logs in by itself. The server's 401 points it to the authorization server
// (Signum.Authorization.AppGrants), it registers with its client metadata document, the user signs in and consents, and it gets a token
// for that endpoint only. No API key goes in this URL.
//
// Lazy-load it from the Layout and show it only to users the server lets in, e.g.
//   {AppContext.isPermissionAuthorized(MyPermission.UseMcpServer) && <React.Suspense fallback={null}><McpLink /></React.Suspense>}
// with the permission the application declares and gives to AgentMcpServer.Options.Permission: this file stays out of the main bundle.
export default function McpLink(p: {
  /** Where MapAgentMcpServer mounted the server (Options.Path). */
  path?: string;
  /** The text of the link. */
  children?: React.ReactNode;
}): React.JSX.Element {

  function show(e: React.MouseEvent<any>): void {
    e.preventDefault();
    const url = window.location.origin + AppContext.toAbsoluteUrl(p.path ?? "/api/mcp");
    void MessageModal.show({
      title: McpMessage.McpServer.niceToString(),
      buttons: "ok",
      message: (
        <div className="sf-mcp-link">
          <p>{McpMessage.AddThisAddressToYourMcpClientAsARemoteServer.niceToString()}</p>
          <div className="d-flex align-items-start gap-2 mb-3">
            <code className="mb-0 text-break">{url}</code>
            <CopyButton getText={() => url} title={McpMessage.Copy.niceToString()}>{McpMessage.Copy.niceToString()}</CopyButton>
          </div>
          <p className="mb-1">{McpMessage.TheClientOpensThisApplicationToSignYouInAndAsksForYourConsentNoKeyOrPasswordGoesIntoIt.niceToString()}</p>
          <p className="text-muted mb-0">{McpMessage.AClientUsedHereForTheFirstTimeMayWaitUntilAnAdministratorApprovesIt.niceToString()}</p>
        </div>
      ),
    });
  }

  return <LinkButton className="nav-link sf-mcp" onClick={show} title={McpMessage.McpServer.niceToString()}>{p.children ?? "MCP"}</LinkButton>;
}
