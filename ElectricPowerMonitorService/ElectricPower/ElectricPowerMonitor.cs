using System;
using System.Reactive;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Threading;
using System.Threading.Tasks;

using ElectricPowerMonitorService.ElectricPower.Meter;

using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace ElectricPowerMonitorService.ElectricPower {
	public class ElectricPowerMonitor : IDisposable {
		private readonly CompositeDisposable _disposables;
		private readonly SerialDisposable _currentSession;
		private readonly Subject<(DateTime, int)> _electricPowerReceivedSubject;
		private readonly ILogger<ElectricPowerMonitor> _logger;
		private readonly string _electricPowerMonitorId;
		private readonly string _electricPowerMonitorPassword;
		private readonly string _hubUrl;
		private readonly string _methodName;
		private volatile bool _disposedValue;

		public ElectricPowerMonitor(ILogger<ElectricPowerMonitor> logger, IConfiguration configuration) {
			this._logger = logger;
			this._disposables = new CompositeDisposable();
			this._currentSession = new SerialDisposable();
			this._disposables.Add(this._currentSession);
			this._electricPowerReceivedSubject = new Subject<(DateTime, int)>();
			this._disposables.Add(this._electricPowerReceivedSubject);
			var epmSection = configuration.GetSection("ElectricPowerMonitor");
			this._electricPowerMonitorId = epmSection.GetSection("ID").Get<string>();
			this._electricPowerMonitorPassword = epmSection.GetSection("Password").Get<string>();
			var signalRSection = configuration.GetSection("SignalR");
			this._hubUrl = signalRSection.GetSection("HubUrl").Value;
			this._methodName = signalRSection.GetSection("MethodName").Value;
		}

		/// <summary>
		/// 監視開始
		/// </summary>
		public async Task StartAsync() {
			var hubConnection = new HubConnectionBuilder()
				.WithUrl(this._hubUrl)
				.WithAutomaticReconnect(new EndlessRetryPolicy(3))
				.Build();
			await hubConnection.StartAsync();
			this._electricPowerReceivedSubject.AsObservable().Subscribe(x => {
				try {
					hubConnection.InvokeAsync(
						this._methodName,
						x.Item1,
						x.Item2)
						.ContinueWith(
							t => this._logger.LogWarning(t.Exception?.GetBaseException(), "電力量出力時エラー"),
							TaskContinuationOptions.OnlyOnFaulted);
				} catch (Exception e) {
					this._logger.LogWarning(e, "電力量出力時エラー");
				}
				this._logger.LogTrace(x.ToString());
			});

			this.StartCore();
		}

		/// <summary>
		/// 監視開始
		/// </summary>
		private void StartCore() {
			while (!this._disposedValue) {
				try {
					this.ConnectAndMonitor();
				} catch (Exception e) {
					this._logger.LogWarning(e, "電力量監視開始時例外");
					Thread.Sleep(5000);
					continue;
				}
				break;
			}
		}

		/// <summary>
		/// 接続・監視
		/// </summary>
		private void ConnectAndMonitor() {
			var op = new MeterReader();
			CompositeDisposable? session = null;
			try {
				op.Initialize(this._electricPowerMonitorId, this._electricPowerMonitorPassword);
				var channel = op.ScanChannel() ?? throw new InvalidOperationException("チャンネルが見つかりませんでした");

				this._logger.LogInformation($"チャンネル取得[channel:{channel.Channel}] [addr:{channel.Addr}]");

				var address = op.Connect(channel);
				this._logger.LogInformation("接続完了");

				session = new CompositeDisposable(op);
				var timerLoop = Observable.Interval(TimeSpan.FromSeconds(1))
					.Synchronize()
					.Select(_ => (DateTime?)DateTime.Now)
					.Do(x => {
						if (op.Measurement(address) is not { } result) {
							return;
						}

						this._electricPowerReceivedSubject.OnNext(((DateTime, int))(x!, result));
					})
					.Catch((MeterReader.MeterReaderException e) => {
						this._logger.LogWarning(e, "電力量監視時例外");
						return Observable.Return<DateTime?>(null);
					})
					.Repeat()
					.Select(x => x == null ? (int?)null : 0)
					.Scan(0, (count, val) => val == null ? count + 1 : 0)
					.Where(count => count >= 3)
					.Take(1)
					.Subscribe(_ => {
						// 3回連続で失敗したら現在のセッションを解放してから接続をやり直し
						this._currentSession.Disposable = Disposable.Empty;
						if (!this._disposedValue) {
							this.StartCore();
						}
					});
				session.Add(timerLoop);
				this._currentSession.Disposable = session;
			} catch {
				// 接続・監視開始の途中で失敗した場合は確実にシリアルポートを解放する
				if (session != null) {
					session.Dispose();
				} else {
					op.Dispose();
				}
				throw;
			}
		}

		protected virtual void Dispose(bool disposing) {
			if (this._disposedValue) {
				return;
			}

			this._disposedValue = true;

			if (disposing) {
				this._disposables.Dispose();
			}
		}

		public void Dispose() {
			this.Dispose(true);
			GC.SuppressFinalize(this);
		}
	}
}
