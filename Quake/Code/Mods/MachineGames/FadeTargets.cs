namespace Quake.Mods.MachineGames;

[Hide]
public sealed class FadeTargets : Component
{
	[Property] public string Target { get; set; }
	[Property] public float Duration { get; set; }
	[Property] public MapTrigger[] Counters { get; set; }

	public void Activate()
	{
		if ( !Networking.IsHost ) return;
		_ = BeginFade();
	}

	private async Task BeginFade()
	{
		// The last monster can fire the counter before its corpse has been created.
		await GameTask.Yield();
		if ( !IsValid ) return;
		foreach ( var corpse in Scene.GetAllComponents<MonsterCorpse>() )
			if ( corpse.MapTarget == Target ) Fade( corpse.GameObject );
		if ( Counters is not null )
			foreach ( var counter in Counters )
				if ( counter.IsValid() ) Fade( counter.GameObject );
	}

	private void Fade( GameObject target )
	{
		var effect = target.GetOrAddComponent<TargetFade>();
		effect.Seconds = Duration;
		effect.Remaining = Duration;
		if ( target.Network.Active ) target.Network.Refresh( effect );
	}
}

[Hide]
public sealed class TargetFade : Component
{
	[Sync( SyncFlags.FromHost )] public TimeUntil Remaining { get; set; }
	[Sync( SyncFlags.FromHost )] public float Seconds { get; set; }

	private SkinnedModelRenderer renderer;

	protected override void OnStart()
	{
		renderer = GetComponent<SkinnedModelRenderer>();
		if ( renderer.IsValid() && renderer.Model is { IsError: false } model
			&& Material.Load( $"{model.ResourcePath}/translucent.vmat" ) is { IsError: false } material )
			renderer.MaterialOverride = material;
	}

	protected override void OnUpdate()
	{
		if ( Seconds <= 0 ) return;
		if ( Remaining <= 0 && Networking.IsHost ) GameObject.Destroy();
		else if ( renderer.IsValid() )
			renderer.Tint = renderer.Tint.WithAlpha( System.Math.Clamp( (float)Remaining / Seconds, 0, 1 ) );
	}
}
