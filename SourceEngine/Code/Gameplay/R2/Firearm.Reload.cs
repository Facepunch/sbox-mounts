using System;

namespace Source1.R2;

public sealed partial class Firearm
{
	internal const int MaxReloadStage = 5;
	const int ReloadEventBase = 78;
	const string ReloadEventPrefix = "AE_WPN_RELOAD_MILESTONE_";

	int _reloadInitialClip;
	[Sync( SyncFlags.FromHost )] int SavedReloadStage { get; set; }
	[Sync( SyncFlags.FromHost )] int SavedReloadClip { get; set; }
	double _reloadStartedAt;
	string _reloadClip;

	internal static string ReloadClip( bool empty, int stage )
	{
		var prefix = empty ? "reload_empty" : "reload";
		return stage == 0 ? $"{prefix}_seq" : $"{prefix}_late{stage}_seq";
	}

	internal override string SelectReloadClip() => _reloadClip;

	void ConfigureReload()
	{
		_reloadInitialClip = Clip1;
		_reloadStartedAt = Time.NowDouble;
		_reloadClip = null;

		if ( Script is not { } script || NpcControlled ) return;

		if ( IncrementalReloading )
		{
			if ( script.ReloadSegmentLoop <= 0 ) return;
			ReloadStartTime = _reloadStartedEmpty ? EmptyReloadTime : PartialReloadTime;
			ReloadTime = script.ReloadSegmentLoop;
			var end = _reloadStartedEmpty ? script.ReloadSegmentEmptyEnd : script.ReloadSegmentEnd;
			if ( end > 0 && WeaponModel is WeaponViewModel view && view.Renderer?.Model is { IsError: false } model )
			{
				var clipDuration = WeaponClips.Duration( model, view.ReloadEnd );
				if ( clipDuration > 0 ) view.ReloadPlaybackRate = clipDuration / end;
			}
			return;
		}

		if ( PartialReloadTime <= 0 ) return;
		// A shot since cancellation invalidates the milestone, including shots from a remote owner.
		var stage = Clip1 == SavedReloadClip ? SavedReloadStage : 0;
		if ( Networking.IsHost ) SavedReloadStage = stage;
		var duration = GetReloadDuration( _reloadStartedEmpty, stage );
		Setup.MagazineReloadTimes = _reloadStartedEmpty ? (PartialReloadTime, duration) : (duration, EmptyReloadTime);
	}

	float GetReloadDuration( bool empty, int stage )
	{
		var times = empty ? Script.ReloadEmptyLateTimes : Script.ReloadLateTimes;
		if ( stage == 0 || stage > times.Length || times[stage - 1] <= 0 )
			return empty ? EmptyReloadTime : PartialReloadTime;

		_reloadClip = ReloadClip( empty, stage );
		return times[stage - 1];
	}

	protected override void OnReloadCancelled()
	{
		base.OnReloadCancelled();
		if ( !Networking.IsHost || NpcControlled || IncrementalReloading || ReloadTime <= 0 ) return;
		if ( Clip1 != _reloadInitialClip )
		{
			SavedReloadStage = 0;
			return;
		}
		var model = (WeaponModel as ViewModel)?.Renderer?.Model ?? Setup.ViewModel;
		if ( model is not { IsError: false } ) return;

		var sequences = ModelSequences.Of( model );
		var sequence = sequences.Get( _reloadClip ?? ReloadClip( _reloadInitialClip == 0, 0 ) );
		if ( sequence is null ) return;

		var progress = (Time.NowDouble - _reloadStartedAt) / ReloadTime;
		foreach ( var item in sequence.Events )
		{
			if ( item.Cycle > progress ) continue;
			var stage = item.Id - ReloadEventBase;
			if ( !string.IsNullOrWhiteSpace( item.Name ) )
			{
				if ( !item.Name.StartsWith( ReloadEventPrefix, StringComparison.OrdinalIgnoreCase ) ) continue;
				if ( !int.TryParse( item.Name[ReloadEventPrefix.Length..], out stage ) ) continue;
			}
			if ( stage <= SavedReloadStage || stage > MaxReloadStage ) continue;
			if ( sequences.Get( ReloadClip( _reloadInitialClip == 0, stage ) ) is null ) continue;
			SavedReloadClip = _reloadInitialClip;
			SavedReloadStage = stage;
		}
	}

	protected override void OnReloadInserted()
	{
		// The engine already transferred the first round of this segment.
		if ( Networking.IsHost && !NpcControlled && Script is { SegmentedReloadSize: > 1 } script )
		{
			var extra = Math.Min( ReloadFillTarget - Clip1, script.SegmentedReloadSize - 1 );
			if ( extra > 0 ) Clip1 += TakeReserveAmmo( PrimaryAmmoType, extra );
		}
		base.OnReloadInserted();
	}
}
