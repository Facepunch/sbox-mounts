namespace IWEngine.ModernWarfare2;

/// <summary>What flashes and stun grenades do: they blind people, or slow them down. Everyone has their own on their own computer.</summary>
[Hide]
public sealed class Dazes : GameObjectSystem<Dazes>
{
	const float FlashTime = 6, LeastFlash = 0.25f, LeastStun = 2, MostStun = 6, NearFlash = 0.25f, BehindFlash = 0.35f;
	const float StunTurn = 0.35f, StunSway = 2.2f;
	const string Ringing = "flashbang_tinnitus_loop", RingEnd = "flashbang_tinnitus_end";

	TimeUntil _blind = 0, _stunned = 0;
	float _flash;
	Angles _look;
	SoundHandle _ring;

	/// <summary>How well the player can move, up to 1.</summary>
	internal static float Speed => Current is { } own && !own._stunned ? 0.45f : 1;

	public Dazes( Scene scene ) : base( scene )
	{
		Listen( Stage.FinishUpdate, 0, Tend, "Modern Warfare 2 stun" );
		Listen( Stage.PrepareRender, 2, Draw, "Modern Warfare 2 flash" );
	}

	/// <summary>Reach everyone who isn't behind something, on the host.</summary>
	/// <param name="source">What went off.</param>
	internal static void Spread( Scene scene, Vector3 at, float radius, bool flash, GameObject source )
	{
		bool reaches( Vector3 eye, GameObject who ) => eye.Distance( at ) < radius && !scene.Trace.Ray( at, eye ).IgnoreGameObjectHierarchy( source ).IgnoreGameObjectHierarchy( who ).WithCollisionRules( "bullet" )
			.WithoutTags( "playercontroller", "trigger", "playerclip", "projectile", EnemySoldier.PassableTag ).Run().Hit;
		foreach ( var soldier in scene.GetAllComponents<EnemySoldier>().Where( x => !x.IsGone && reaches( x.EyesAt, x.GameObject ) ).ToArray() )
		{
			float time = TimeOf( at, soldier.EyesAt, soldier.State.Eyes.Forward, radius, flash );
			soldier.Daze( time );
			Match.Current?.Dazed( soldier.GameObject, flash, time );
		}
		foreach ( var player in scene.GetAllComponents<PlayerController>().Where( x => reaches( x.EyeTransform.Position, x.GameObject ) ).ToArray() )
		{
			float time = TimeOf( at, player.EyeTransform.Position, player.EyeAngles.Forward, radius, flash );
			Reach( player, time, flash );
			Match.Current?.Dazed( player.GameObject, flash, time );
		}
	}

	/// <summary>Those who are close and look at a flash are blind for longest. A stun only depends on how close it is.</summary>
	static float TimeOf( Vector3 at, Vector3 eye, Vector3 way, float radius, bool flash )
	{
		float far = Math.Clamp( at.Distance( eye ) / MathF.Max( 1, radius ), 0, 1 );
		if ( !flash ) return MathX.Lerp( MostStun, LeastStun, far );
		float near = 1 - Math.Clamp( (far - NearFlash) / (1 - NearFlash), 0, 1 ), faces = MathX.Remap( Vector3.Dot( way, (at - eye).Normal ), -1, 1, BehindFlash, 1 );
		return near * faces * FlashTime;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Reach( PlayerController player, float time, bool flash )
	{
		if ( Current is not { } own || !player.IsValid() || player.IsProxy || time < LeastFlash ) return;
		if ( !flash )
		{
			own._stunned = MathF.Max( own._stunned, time );
			own._look = player.EyeAngles;
			return;
		}
		own._blind = own._flash = MathF.Max( own._blind, time );
		own._ring?.Stop();
		own._ring = Mount?.Sounds?.StartFlat( Ringing );
	}

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;

	void Tend()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer ) return;
		var me = Scene.GetAllComponents<PlayerController>().FirstOrDefault( x => !x.IsProxy );
		if ( !me.IsValid() || !Sandbox.Npcs.BaseNpc.IsLiveTarget( me.GameObject ) ) (_blind, _stunned) = (0, 0);
		if ( _ring is not null && _blind )
		{
			_ring.Stop( 0.3f );
			_ring = null;
			Mount?.Sounds?.PlayFlat( RingEnd );
		}
		if ( _stunned || !me.IsValid() ) return;
		// Turning is hard, and the head won't keep still
		var turn = (me.EyeAngles - _look).Normal * StunTurn;
		_look += turn + new Angles( MathF.Sin( Time.Now * 2.1f ), MathF.Sin( Time.Now * 1.7f ), 0 ) * StunSway * Time.Delta;
		_look.pitch = Math.Clamp( _look.pitch, -89, 89 );
		me.EyeAngles = _look;
	}

	void Draw()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer || _blind || !Scene.Camera.IsValid() || Replay.Current is { IsOn: true } ) return;
		using var hud = Scene.Camera.BeginHud();
		// All white at first, and then slowly clearing up
		float left = _blind / MathF.Max( 0.01f, _flash );
		hud.Texture( Texture.White, new Rect( 0, 0, Screen.Width, Screen.Height ), Color.White.WithAlpha( Math.Clamp( left * 1.6f, 0, 1 ) ) );
	}

	public override void Dispose()
	{
		_ring?.Stop();
		base.Dispose();
	}
}
