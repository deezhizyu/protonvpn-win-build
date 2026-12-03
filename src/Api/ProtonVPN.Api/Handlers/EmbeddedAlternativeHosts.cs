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
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("ProtonVPN.Api.Tests")]

namespace ProtonVPN.Api.Handlers;

internal static class EmbeddedAlternativeHosts
{
    private const string DefaultApiHost = "vpn-api.proton.me";
    private const string ResourceName = "ProtonVPN.Api.ProtonAlternativeHosts.seed";
    private const int MaxHosts = 8;

    public static IList<string> Get(string apiHost, DateTimeOffset now)
    {
        if (!string.Equals(apiHost, DefaultApiHost, StringComparison.OrdinalIgnoreCase))
        {
            return [];
        }

        using Stream? stream = typeof(EmbeddedAlternativeHosts).Assembly.GetManifestResourceStream(ResourceName);
        if (stream is null)
        {
            return [];
        }

        using StreamReader reader = new(stream);
        return Read(reader, now);
    }

    internal static IList<string> Read(TextReader reader, DateTimeOffset now)
    {
        if (!long.TryParse(reader.ReadLine(), NumberStyles.None, CultureInfo.InvariantCulture, out long expires) ||
            expires <= now.ToUnixTimeSeconds())
        {
            return [];
        }

        List<string> hosts = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        while (hosts.Count < MaxHosts && reader.ReadLine() is { } line)
        {
            if (IPAddress.TryParse(line, out IPAddress? address) &&
                address.AddressFamily == AddressFamily.InterNetwork &&
                address.ToString() == line && seen.Add(line))
            {
                hosts.Add(line);
            }
        }
        return hosts;
    }
}
