namespace Source1.JabroniBrawl;

[Hide]
public sealed class HallucinationExposure : Component
{
	const float Duration = 20;
	[Sync( SyncFlags.FromHost )] TimeUntil End { get; set; }
	public bool Exposed => End > 0;

	internal static void Apply( GameObject target )
	{
		if ( !target.IsValid() || !target.GetComponent<PlayerController>().IsValid()
			|| Npcs.HealthOf( target ) is { Health: <= 0 } ) return;

		var exposure = target.Children.Select( child => child.GetComponent<HallucinationExposure>() ).FirstOrDefault( child => child.IsValid() );
		if ( exposure.IsValid() )
		{
			exposure.End = Duration;
			return;
		}

		var go = new GameObject( target, false, "Jabroni hallucinations" );
		exposure = go.AddComponent<HallucinationExposure>();
		exposure.End = Duration;
		go.Enabled = true;
		go.NetworkSpawn();
	}

	protected override void OnFixedUpdate()
	{
		if ( Networking.IsHost && (!Exposed || Npcs.HealthOf( GameObject.Parent ) is { Health: <= 0 }) )
			GameObject.Destroy();
	}
}
