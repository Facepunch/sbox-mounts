using Sandbox.Npcs;

namespace Diesel;

/// <summary>Source voice events, rate-limited by the host and played on every peer.</summary>
[Title( "PAYDAY NPC Voice" ), Group( "PAYDAY" )]
public sealed class PaydayNpcVoice : Component
{
	[Property] public SoundEvent ContactSound { get; set; }
	[Property] public SoundEvent PainSound { get; set; }
	[Property] public SoundEvent DeathSound { get; set; }
	[Property] public SoundEvent PanicSound { get; set; }
	TimeUntil nextLine;
	SoundHandle voice;
	bool alerted;

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost ) return;
		var npc = GetComponent<BaseNpc>();
		if ( !npc.IsValid() || npc.Health <= 0 ) return;
		bool alert = npc is PaydayCivilian civilian ? civilian.Panicking : npc.Senses?.VisibleHostiles.Count > 0;
		if ( alert && !alerted ) Say( npc is PaydayCivilian ? 3 : 0 );
		alerted = alert;
	}

	internal void Say( int kind )
	{
		if ( !Networking.IsHost || (kind != 2 && nextLine > 0) ) return;
		if ( kind != 2 && Line( kind ) is null ) return;
		nextLine = kind == 1 ? 3 : 8;
		PlayLine( kind, WorldPosition + Vector3.Up * 60 );
	}

	SoundEvent Line( int kind ) => kind switch { 0 => ContactSound, 1 => PainSound, 2 => DeathSound, 3 => PanicSound, _ => null };

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayLine( int kind, Vector3 position )
	{
		var sound = Line( kind );
		voice?.Stop();
		voice = null;
		if ( sound is null ) return;
		// Death audio is detached: BaseNpc destroys its live object after creating the corpse.
		var handle = Sound.Play( sound, position );
		if ( kind != 2 ) voice = handle;
	}

	protected override void OnDisabled()
	{
		voice?.Stop();
		voice = null;
		base.OnDisabled();
	}
}
