using Signum.Basics;
using Signum.Entities;
using Signum.Files;

namespace Signum.Canary.Test.AccessPaths;

/// <summary>
/// FilesController: files are handed out as they are, without the serializer that hides types and properties.
/// </summary>
[Collection(CanaryHost.Collection)]
public class FilesTests
{
    static CanaryHost Host => CanaryHost.Current;

    /// <summary>The e-mail body case: the big text of an entity, stored as a file, asked for by type, id and property route.</summary>
    [Theory, MemberData(nameof(Cases.Users), MemberType = typeof(Cases))]
    public void DownloadEmbeddedFilePath_OrderNotes(string userName)
    {
        var t = Cases.Type(CanaryMarker.CleanName(typeof(OrderEntity)));
        var user = Cases.User(userName);
        var access = Expectations.For(user, t.Type);
        var report = new Report();

        var route = PropertyRoute.Construct((OrderEntity e) => e.Notes.Mixin<BigStringMixin>().File).PropertyString();

        foreach (var row in CanaryCatalog.Rows(t.Type))
        {
            var response = report.Scan(Host.Send(Routes.DownloadEmbeddedFilePath, user,
                $"api/files/downloadEmbeddedFilePath/{t.CleanName}/{row.Id}?route={Uri.EscapeDataString(route)}"));

            if (access.Sees(user, row))
            {
                if (!response.IsSuccess)
                    report.Status(response, "200 for " + row);
                else
                    report.Missing(response, [row.Marker(nameof(OrderEntity.Notes))]);
            }
            else
            {
                if (!response.IsDenied)
                    report.Status(response, "401, 403 or 404 for " + row);
            }
        }

        report.Assert();
    }
}
