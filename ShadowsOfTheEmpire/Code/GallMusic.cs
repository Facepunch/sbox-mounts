using Sandbox;

namespace ShadowsOfTheEmpire;

// 49CDD7 and 49BE90..49BFE6 select Track13 for both Gall sections.
// 49C022 selects Track12. No new selection on the Slave I reveal or LEnd.
public sealed class GallMusic : Component
{
	[Sync( SyncFlags.FromHost ), Change( nameof( OnBossChanged ) )]
	bool Boss { get; set; }
	SoundHandle loop;

	internal void BeginBoss()
	{
		if ( !Boss && Networking.IsHost ) Boss = true;
	}

	protected override void OnEnabled()
	{
		if ( !Scene.IsEditor ) loop = EchoEncounter.StartMusic( Boss ? "12" : "13" );
	}

	void OnBossChanged( bool previous, bool current )
	{
		if ( !Active || Scene.IsEditor || previous == current ) return;
		// Keep the existing loop if the replacement file is absent.
		var next = EchoEncounter.StartMusic( current ? "12" : "13" );
		if ( next == null ) return;
		loop?.Stop();
		loop = next;
	}

	protected override void OnDisabled()
	{
		loop?.Stop();
		loop = null;
	}
}
