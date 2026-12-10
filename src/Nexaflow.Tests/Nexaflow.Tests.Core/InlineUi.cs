using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nexaflow.Shell.Models;
using Nexaflow.Shell.Services;
using Nexaflow.Features.Common;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Core.Unit;

/// <summary>A UI thread that is always the calling one: what is posted to it runs at once.</summary>
internal sealed class InlineUi : IUiThread
{
    public bool IsCurrent => true;
    public void Run(Action action) => action();
    public T Run<T>(Func<T> func) => func();
    public Task RunAsync(Action action) { action(); return Task.CompletedTask; }
    public Task<T> RunAsync<T>(Func<Task<T>> action) => action();
    public void Post(Action action) => action();
    public void PostInBackground(Action action) => action();
    public IUiTimer CreateTimer(TimeSpan interval, Action tick, UiTimerPriority priority, bool once) => new StillTimer(interval);
}
