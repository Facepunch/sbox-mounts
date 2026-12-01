namespace Source1.JabroniBrawl;

/// <summary>The radio is jammed by chaff or a deployed Jammer while this condition is active.</summary>
[Hide]
public sealed class RadioJam : Component
{
	const float Duration = 60;
	[Sync( SyncFlags.FromHost )] TimeUntil End { get; set; }
	public bool Jammed => End > 0;

	internal static void Apply( GameObject target, float duration = Duration )
	{
		if ( Npcs.HealthOf( target ) is { Health: <= 0 } ) return;

		var condition = target.GetComponentInChildren<RadioJam>();
		if ( condition.IsValid() )
		{
			if ( duration > condition.End ) condition.End = duration;
			return;
		}

		var go = new GameObject( target, false, "Jabroni radio jam" );
		condition = go.AddComponent<RadioJam>();
		condition.End = duration;
		go.NetworkSpawn( true, null );
	}

	protected override void OnFixedUpdate()
	{
		if ( Networking.IsHost && (!Jammed || Npcs.HealthOf( GameObject.Parent ) is { Health: <= 0 }) )
			GameObject.Destroy();
	}
}
