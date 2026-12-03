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
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Authentication;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NSubstitute;
using Polly.Timeout;
using ProtonVPN.Api.Handlers.Retries;
using ProtonVPN.Api.Tests.Mocks;
using ProtonVPN.Logging.Contracts;
using RichardSzalay.MockHttp;

namespace ProtonVPN.Api.Tests.Handlers.Retries
{
    [TestClass]
    public class RetryingHandlerTest
    {
        private const string BASE_API_URL = "http://127.0.0.1";

        [TestMethod]
        public async Task It_ShouldRetry_WhenRequestFails()
        {
            // Arrange
            const int maxRetries = 3;
            MockHttpMessageHandler mockHttpMessageHandler = new();
            MockedRequest request = mockHttpMessageHandler.When("*")
                .Respond(_ =>
                {
                    HttpResponseMessage response = new(HttpStatusCode.TooManyRequests);
                    response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(1));
                    return response;
                });
            HttpClient httpClient = GetHttpClient(maxRetries, mockHttpMessageHandler);

            // Act
            await httpClient.SendAsync(new HttpRequestMessage());

            // Assert
            mockHttpMessageHandler.GetMatchCount(request).Should().Be(maxRetries + 1);
        }

        [TestMethod]
        [DataRow(HttpStatusCode.ServiceUnavailable)]
        [DataRow(HttpStatusCode.TooManyRequests)]
        public async Task It_ShouldNotRetryWithoutRetryAfterHeader(HttpStatusCode httpStatusCode)
        {
            // Arrange
            const int maxRetries = 3;
            MockHttpMessageHandler mockHttpMessageHandler = new();
            MockedRequest request = mockHttpMessageHandler.When("*").Respond(_ => new(httpStatusCode));
            HttpClient httpClient = GetHttpClient(maxRetries, mockHttpMessageHandler);

            // Act
            await httpClient.SendAsync(new HttpRequestMessage());

            // Assert
            mockHttpMessageHandler.GetMatchCount(request).Should().Be(1);
        }

        [TestMethod]
        [DataRow(HttpStatusCode.RequestTimeout)]
        [DataRow(HttpStatusCode.BadGateway)]
        public async Task It_ShouldRetryOnce(HttpStatusCode httpStatusCode)
        {
            // Arrange
            const int maxRetries = 1;
            MockHttpMessageHandler mockHttpMessageHandler = new();
            MockedRequest request = mockHttpMessageHandler.When("*").Respond(_ => new(httpStatusCode));
            HttpClient httpClient = GetHttpClient(maxRetries, mockHttpMessageHandler);

            // Act
            await httpClient.SendAsync(new HttpRequestMessage());

            // Assert
            mockHttpMessageHandler.GetMatchCount(request).Should().Be(maxRetries + 1);
        }

        [TestMethod]
        [DataRow(HttpStatusCode.ServiceUnavailable)]
        [DataRow(HttpStatusCode.BadRequest)]
        [DataRow(HttpStatusCode.Unauthorized)]
        [DataRow(HttpStatusCode.Forbidden)]
        [DataRow(HttpStatusCode.NotFound)]
        [DataRow(HttpStatusCode.Conflict)]
        [DataRow(HttpStatusCode.UnprocessableEntity)]
        public async Task It_ShouldNotRetry(HttpStatusCode httpStatusCode)
        {
            // Arrange
            const int maxRetries = 0;
            MockHttpMessageHandler mockHttpMessageHandler = new();
            MockedRequest request = mockHttpMessageHandler.When("*").Respond(_ => new(httpStatusCode));
            HttpClient httpClient = GetHttpClient(maxRetries, mockHttpMessageHandler);

            // Act
            await httpClient.SendAsync(new HttpRequestMessage());

            // Assert
            mockHttpMessageHandler.GetMatchCount(request).Should().Be(maxRetries + 1);
        }

        [TestMethod]
        public void It_ShouldTimeOut()
        {
            // Arrange
            const int maxRetries = 0;

            MockHttpMessageHandler innerHandler = new();
            innerHandler.When("*").Respond(_ => new HttpResponseMessage(HttpStatusCode.OK));
            HttpClient httpClient = GetHttpClient(maxRetries, innerHandler);

            // Act
            Task.Delay(TimeSpan.FromMilliseconds(200))
                .ContinueWith(_ => innerHandler.Flush());

            Func<Task> action = () => httpClient.SendAsync(new HttpRequestMessage());

            // Assert
            action.Should().ThrowAsync<TimeoutRejectedException>();
        }

        [TestMethod]
        [DataRow(true, 1)]
        [DataRow(false, 2)]
        public async Task It_ShouldSkipTlsAuthenticationRetriesButKeepTransientRetries(bool isTlsFailure, int expectedAttempts)
        {
            HttpRequestException failure = isTlsFailure
                ? new HttpRequestException("TLS handshake failed", new AuthenticationException("Certificate rejected"))
                : new HttpRequestException("Transient transport failure");
            using FailingHttpHandler innerHandler = new(failure);
            using RetryingHandler handler = new(GetRetryPolicyProvider(1)) { InnerHandler = innerHandler };
            using HttpClient client = new(handler);

            Func<Task> sendAsync = () => client.GetAsync(BASE_API_URL);

            var result = await sendAsync.Should().ThrowAsync<HttpRequestException>();
            result.Which.Should().BeSameAs(failure);
            innerHandler.Attempts.Should().Be(expectedAttempts);
        }

        private sealed class FailingHttpHandler(HttpRequestException failure) : HttpMessageHandler
        {
            public int Attempts { get; private set; }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Attempts++;
                return Task.FromException<HttpResponseMessage>(failure);
            }
        }

        private IRetryPolicyProvider GetRetryPolicyProvider(int retryCount)
        {
            IRetryCountProvider retryCountProvider = Substitute.For<IRetryCountProvider>();
            retryCountProvider.GetRetryCount(Arg.Any<HttpRequestMessage>()).Returns(retryCount);

            IRequestTimeoutProvider requestTimeoutProvider = Substitute.For<IRequestTimeoutProvider>();
            requestTimeoutProvider.GetTimeout(Arg.Any<HttpRequestMessage>()).Returns(TimeSpan.FromSeconds(1));

            ILogger logger = Substitute.For<ILogger>();

            return new RetryPolicyProvider(logger, new SleepDurationProvider(), retryCountProvider,
                requestTimeoutProvider);
        }

        private HttpClient GetHttpClient(int maxRetries, MockHttpMessageHandler mockHttpMessageHandler)
        {
            MockOfLoggingHandler loggingHandler = new(mockHttpMessageHandler);
            RetryingHandler handler = new(GetRetryPolicyProvider(maxRetries)) { InnerHandler = loggingHandler };
            return new(handler) { BaseAddress = new Uri(BASE_API_URL) };
        }
    }
}