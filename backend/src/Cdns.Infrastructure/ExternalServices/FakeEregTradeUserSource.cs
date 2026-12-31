using Cdns.Application.DTOs.Sync;
using Cdns.Application.Interfaces;

namespace Cdns.Infrastructure.ExternalServices;

/// <summary>
/// Development/test stand-in for eReg (eReg is only reachable from the Customs server).
/// Returns a fixed set of rows that covers the real data shapes found on 2026-12-01.
/// Tests can replace the rows via the constructor.
/// </summary>
public class FakeEregTradeUserSource : IEregTradeUserSource
{
    private readonly IReadOnlyList<EregTradeUserRow> _rows;

    public FakeEregTradeUserSource() : this(DefaultRows) { }

    public FakeEregTradeUserSource(IReadOnlyList<EregTradeUserRow> rows) => _rows = rows;

    public Task<IReadOnlyList<EregTradeUserRow>> ReadActiveUsersAsync(CancellationToken cancellationToken)
        => Task.FromResult(_rows);

    // Made-up data. One row per real-world shape we saw in eReg.
    private static readonly IReadOnlyList<EregTradeUserRow> DefaultRows = new[]
    {
        Row(90001, "owner@abc.lk",       "ABC Traders",        "123456789"),       // normal
        Row(90002, "Boss@XYZ.LK",        "XYZ Imports",        "223456789-1"),     // uppercase email, branch TIN
        Row(90003, "vat@vat.lk",         "VAT Holdings",       "323456789-7000"),  // VAT-style TIN
        Row(90004, "person@mail.lk",     "Person A",           "423456789V"),      // old NIC
        Row(90005, "newnic@mail.lk",     "Person B",           "199012345678"),    // new 12-digit NIC (flagged)
        Row(90006, "twoco@mail.lk",      "Two Co One",         "523456789"),       // same email ...
        Row(90007, "TwoCo@mail.lk ",     "Two Co Two",         "623456789"),       // ... on two companies
        Row(90008, "short@mail.lk",      "Short TIN Co",       "12345"),           // rejected (TIN < 9)
        Row(90009, "",                   "No Email Co",        "723456789"),       // skipped (no email)
    };

    private static EregTradeUserRow Row(long id, string username, string company, string tin) =>
        new() { EregId = id, Username = username, Company = company, Tin = tin };
}