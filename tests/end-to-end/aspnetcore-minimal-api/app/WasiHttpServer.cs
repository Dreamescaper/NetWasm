// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipelines;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;

namespace MinimalApiApp;

// Runs an ASP.NET Core request pipeline over a request/response pair from wasi:http. There is no
// accept loop: the component host calls the service once per request.
public sealed class WasiHttpServer(RequestDelegate pipeline, IServiceProvider services)
{
    public async Task<HttpResponseMessage> HandleAsync(HttpRequestMessage request)
    {
        byte[] body;
        try
        {
            body = request.Content is null ? Array.Empty<byte>() : await request.Content.ReadAsByteArrayAsync();
        }
        catch (Exception exception)
        {
            throw new StageException("ReadBody", exception);
        }

        RequestContext context;
        try
        {
            context = new RequestContext(request, body);
        }
        catch (Exception exception)
        {
            throw new StageException("RequestContext", exception);
        }

        var features = new FeatureCollection();
        features.Set<IHttpRequestFeature>(context);
        features.Set<IHttpResponseFeature>(context);
        features.Set<IHttpResponseBodyFeature>(context);
        features.Set<IHttpRequestBodyDetectionFeature>(context);
        features.Set<IHttpRequestIdentifierFeature>(context);

        DefaultHttpContext httpContext;
        try
        {
            httpContext = new DefaultHttpContext(features);
        }
        catch (Exception exception)
        {
            throw new StageException("CreateContext", exception);
        }

        Exception? error = null;
        using (var scope = services.CreateScope())
        {
            httpContext.RequestServices = scope.ServiceProvider;
            try
            {
                await pipeline(httpContext);
            }
            catch (Exception exception)
            {
                error = exception;
            }
        }

        try
        {
            return await context.CreateResponseAsync(request, error);
        }
        catch (Exception exception)
        {
            throw new StageException("CreateResponse", exception);
        }
    }

    private sealed class RequestContext :
        IHttpRequestFeature,
        IHttpResponseFeature,
        IHttpResponseBodyFeature,
        IHttpRequestBodyDetectionFeature,
        IHttpRequestIdentifierFeature
    {
        private readonly List<(Func<object, Task> Callback, object State)> _onStarting = [];
        private readonly List<(Func<object, Task> Callback, object State)> _onCompleted = [];
        private readonly MemoryStream _responseBody = new();
        private readonly IHeaderDictionary _requestHeaders = new HeaderDictionary();
        private readonly IHeaderDictionary _responseHeaders = new HeaderDictionary();
        private readonly bool _canHaveBody;
        private bool _hasStarted;

        public RequestContext(HttpRequestMessage request, byte[] body)
        {
            var uri = request.RequestUri ?? new Uri("http://localhost/");
            Method = request.Method.Method;
            Scheme = uri.Scheme;
            PathBase = string.Empty;
            Path = uri.AbsolutePath;
            QueryString = uri.Query;
            RawTarget = uri.PathAndQuery;
            Protocol = "HTTP/1.1";
            Body = new MemoryStream(body, writable: false);
            _canHaveBody = body.Length > 0;

            foreach (var header in request.Headers)
            {
                _requestHeaders[header.Key] = new StringValues([.. header.Value]);
            }

            if (request.Content is not null)
            {
                foreach (var header in request.Content.Headers)
                {
                    _requestHeaders[header.Key] = new StringValues([.. header.Value]);
                }
            }

            if (!_requestHeaders.ContainsKey("Host"))
            {
                _requestHeaders["Host"] = uri.Authority;
            }

            TraceIdentifier = Guid.NewGuid().ToString("N");
        }

        public string Protocol { get; set; }
        public string Scheme { get; set; }
        public string Method { get; set; }
        public string PathBase { get; set; }
        public string Path { get; set; }
        public string QueryString { get; set; }
        public string RawTarget { get; set; }
        public Stream Body { get; set; }
        public bool CanHaveBody => _canHaveBody;
        public string TraceIdentifier { get; set; }

        IHeaderDictionary IHttpRequestFeature.Headers
        {
            get => _requestHeaders;
            set => throw new NotSupportedException();
        }

        public int StatusCode { get; set; } = 200;
        public string? ReasonPhrase { get; set; }
        public bool HasStarted => _hasStarted;

        IHeaderDictionary IHttpResponseFeature.Headers
        {
            get => _responseHeaders;
            set => throw new NotSupportedException();
        }

        Stream IHttpResponseFeature.Body
        {
            get => _responseBody;
            set => throw new NotSupportedException();
        }

        Stream IHttpResponseBodyFeature.Stream => _responseBody;

        PipeWriter IHttpResponseBodyFeature.Writer => PipeWriter.Create(_responseBody);

        public void OnStarting(Func<object, Task> callback, object state) => _onStarting.Add((callback, state));

        public void OnCompleted(Func<object, Task> callback, object state) => _onCompleted.Add((callback, state));

        public Task StartAsync(CancellationToken cancellationToken = default)
        {
            _hasStarted = true;
            return Task.CompletedTask;
        }

        public Task SendFileAsync(string path, long offset, long? count, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("SendFile is not supported by the wasi:http server.");

        public Task CompleteAsync()
        {
            _hasStarted = true;
            return Task.CompletedTask;
        }

        public void DisableBuffering()
        {
        }

        public async Task<HttpResponseMessage> CreateResponseAsync(HttpRequestMessage request, Exception? error)
        {
            foreach (var (callback, state) in _onStarting)
            {
                await callback(state);
            }

            if (error is not null)
            {
                StatusCode = (int)HttpStatusCode.InternalServerError;
                _responseHeaders.Clear();
                _responseBody.SetLength(0);
                _responseBody.Write(Encoding.UTF8.GetBytes("ProcessRequest\n" + error));
                _responseHeaders["Content-Type"] = "text/plain; charset=utf-8";
            }

            var response = new HttpResponseMessage((HttpStatusCode)StatusCode)
            {
                RequestMessage = request,
                ReasonPhrase = ReasonPhrase,
            };

            var content = new ByteArrayContent(_responseBody.ToArray());
            foreach (var header in _responseHeaders)
            {
                if (header.Key.Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!content.Headers.TryAddWithoutValidation(header.Key, header.Value.ToArray()))
                {
                    response.Headers.TryAddWithoutValidation(header.Key, header.Value.ToArray());
                }
            }

            response.Content = content;
            _hasStarted = true;

            foreach (var (callback, state) in _onCompleted)
            {
                await callback(state);
            }

            return response;
        }
    }
}

internal sealed class StageException(string stage, Exception inner) : Exception(stage + ": " + inner.Message, inner)
{
    public string Stage { get; } = stage;
}
