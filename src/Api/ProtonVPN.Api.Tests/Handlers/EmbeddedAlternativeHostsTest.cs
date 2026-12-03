/*
 * Copyright (c) 2023 Proton AG
 *
 * This file is part of ProtonVPN.
 *
 * ProtonVPN is free software: you can redistribute it and/or modify
 * it under the terms of the GNU General Public License as published by
 * the Free Software Foundation, either version 3 of the License, or
 * (at your option) any later version.
 *
 * ProtonVPN is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 *
 * You should have received a copy of the GNU General Public License
 * along with ProtonVPN.  If not, see <https://www.gnu.org/licenses/>.
 */

using System;
using System.IO;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ProtonVPN.Api.Handlers;

namespace ProtonVPN.Api.Tests.Handlers;

[TestClass]
public class EmbeddedAlternativeHostsTest
{
    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(100);

    [TestMethod]
    public void Read_RejectsExpiredOrBrokenSeeds()
    {
        foreach (string seed in new[] { "100\n192.0.2.1\n", "99\n192.0.2.1\n", "invalid\n192.0.2.1\n" })
        {
            using StringReader reader = new(seed);
            EmbeddedAlternativeHosts.Read(reader, Now).Should().BeEmpty();
        }
    }

    [TestMethod]
    public void Read_DeduplicatesCanonicalIpv4AndSkipsInvalidLines()
    {
        using StringReader reader = new("101\n192.0.2.1\n192.0.2.1\n192.0.2.2\n127.1\ninvalid\n");
        EmbeddedAlternativeHosts.Read(reader, Now).Should().Equal("192.0.2.1", "192.0.2.2");
    }

    [TestMethod]
    public void Get_IgnoresSeedForOtherApis()
    {
        EmbeddedAlternativeHosts.Get("example.com", DateTimeOffset.UtcNow).Should().BeEmpty();
    }

    [TestMethod]
    public void Get_UsesFreshResourceInSeededCiBuild()
    {
        if (Environment.GetEnvironmentVariable("PROTON_REQUIRE_API_SEED") == "1")
        {
            EmbeddedAlternativeHosts.Get("vpn-api.proton.me", DateTimeOffset.UtcNow).Should().NotBeEmpty();
        }
    }
}
