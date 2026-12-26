using BlackOps2.Formats;

namespace BlackOps2;

/// <summary>A floor that doesn't hold anyone.</summary>
/// <param name="Id">What scripts call it when it breaks. Its boards wait for that as well.</param>
/// <param name="Parts">What is solid until then, and how much later each goes.</param>
/// <param name="Wait">How long it shakes first.</param>
/// <param name="Cue">The effects that go with it.</param>
sealed record FloorPlan( string Id, Volume Over, (Transform At, ZoneBrush[] Blocks, float Later)[] Parts, float Wait, int Cue, string Warning, string Crash )
{
	/// <summary>It holds everyone, until something explodes on it.</summary>
	public bool NeedsBlast { get; init; }
}

/// <summary>Breaks under the first one to step on it. The host says when, and everyone's own copy falls.</summary>
[Hide]
public sealed class WeakFloor : Component
{
	const float PathDelay = 0.15f, ShakeSize = 6, ShakeTime = 1.5f;

	internal FloorPlan Plan { get; set; }
	internal GameObject[] Parts { get; set; } = [];

	bool _broken, _shaking, _checked;
	TimeSince _since;
	TimeUntil _paths;
	bool _wantsPaths;

	internal static string Shaking( string id ) => $"{id} shakes";
	static SoundLibrary Sounds => (Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount)?.Sounds;

	protected override void OnStart() => _since = 100;

	protected override void OnUpdate()
	{
		if ( Plan is null || ZombiesMode.Current is not { } mode ) return;
		bool shaking = mode.IsOpen( Shaking( Plan.Id ) ), broken = mode.IsOpen( Plan.Id );
		if ( shaking && !_shaking && _checked && !broken && Plan.Warning is not null ) Sounds?.PlayAt( Plan.Warning, Plan.Over.Bounds.Center );
		_shaking = shaking;
		if ( broken != _broken )
		{
			_broken = broken;
			_since = _checked ? 0 : 100;
			if ( broken && _checked )
			{
				Sounds?.PlayAt( Plan.Crash, Plan.Over.Bounds.Center );
				Scene.GetAllComponents<MapAmbience>().FirstOrDefault()?.Cue( Plan.Cue );
			}
			_wantsPaths = true;
			_paths = PathDelay;
		}
		_checked = true;
		for ( int i = 0; i < Parts.Length; i++ )
		{
			bool there = !_broken || _since < Plan.Parts[i].Later;
			if ( Parts[i].IsValid() && Parts[i].Enabled != there ) Parts[i].Enabled = there;
		}
		if ( !_wantsPaths || !_paths ) return;
		_wantsPaths = false;
		Scene.NavMesh.RequestTilesGeneration( Plan.Over.Bounds.Grow( 60 ) );
	}
}
