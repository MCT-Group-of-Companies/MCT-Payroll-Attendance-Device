using System.Net;
using MCT.PayrollAttendance.Services;

namespace MCT.PayrollAttendance.Tests;

public class SupabaseHttpClientFactoryTests
{
    [Fact]
    public void OrderAddressesPreferringIpv4_PlacesIpv4BeforeIpv6PreservingRelativeOrder()
    {
        IPAddress v6First = IPAddress.Parse("2606:4700:4700::1111");
        IPAddress v4First = IPAddress.Parse("104.18.38.10");
        IPAddress v6Second = IPAddress.Parse("2606:4700:4700::1001");
        IPAddress v4Second = IPAddress.Parse("172.64.149.246");

        IReadOnlyList<IPAddress> ordered = SupabaseHttpClientFactory.OrderAddressesPreferringIpv4(
            [v6First, v4First, v6Second, v4Second]);

        Assert.Equal([v4First, v4Second, v6First, v6Second], ordered);
    }

    [Fact]
    public void OrderAddressesPreferringIpv4_ReturnsSingleAddressUnchanged()
    {
        IPAddress v6Only = IPAddress.Parse("::1");

        IReadOnlyList<IPAddress> ordered = SupabaseHttpClientFactory.OrderAddressesPreferringIpv4([v6Only]);

        Assert.Equal([v6Only], ordered);
    }
}
