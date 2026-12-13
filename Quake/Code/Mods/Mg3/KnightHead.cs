namespace Quake.Mods.Mg3;

[Hide]
public sealed class KnightHead : Component, Component.ITriggerListener
{
	internal const int Active = 64;
	internal const int Discovered = 128, NewGamePlus = 256, Hugged = 512;
	[Property] public RuneProgress Progress { get; set; }
	[Property] public LevelTransition Level { get; set; }
	[Property] public Model Bunny { get; set; }
	[Property] public string Megahealth { get; set; }
	[Property] public string HeadSound { get; set; }
	[Property] public string BunnySound { get; set; }
	[Property] public Doo OnPickup { get; set; }
	[Sync( SyncFlags.FromHost ), Change( nameof( ShowBunny ) )] private bool IsBunny { get; set; }

	private void ShowBunny( bool previous, bool current )
	{
		if ( current && Bunny is { IsError: false } && GetComponent<ModelRenderer>() is { } renderer ) renderer.Model = Bunny;
	}

	protected override void OnStart()
	{
		if ( !Networking.IsHost || !Progress.IsValid() || (Progress.Collected & Active) == 0 ) return;
		if ( (Progress.Collected & (NewGamePlus | Hugged)) == NewGamePlus )
		{
			IsBunny = true;
			return;
		}

		if ( Megahealth is not null && PrefabFile.Load( Megahealth ) is { } prefab )
		{
			var position = WorldPosition + (WorldRotation.Right - WorldRotation.Forward) * 16;
			var item = GameObject.Clone( prefab, new Transform( position, WorldRotation ) );
			if ( item.GetComponent<HealthPickup>() is { } health ) health.OnPickup = OnPickup;
			if ( Networking.IsActive ) item.NetworkSpawn();
		}
		GameObject.Destroy();
	}

	void ITriggerListener.OnTriggerEnter( Collider other )
	{
		if ( !Networking.IsHost || GameObject.IsDestroyed || !Progress.IsValid() || !other.IsValid()
			|| other.GetComponentInParent<PlayerController>() is not { } player ) return;
		Progress.Collect( IsBunny ? Hugged : Active | Discovered, false );
		if ( !IsBunny && Level.IsValid() ) Level.Skill = Skill.Nightmare;
		MapSecrets.ShowMessage( IsBunny ? "You hugged the bunny!" : "Bloody Nightmare selected", player.Network.Owner );
		if ( (IsBunny ? BunnySound : HeadSound) is { } sound ) MapAudio.Play( sound, player.WorldPosition );
		player.RunDoo( OnPickup, c => c.SetArgument( "user", player.GameObject ) );
		GameObject.Destroy();
	}
}
