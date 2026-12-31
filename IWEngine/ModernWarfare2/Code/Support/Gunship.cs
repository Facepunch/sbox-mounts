namespace ModernWarfareTwo;

/// <summary>The AC-130 with its three guns, which goes round and round while whoever called it shoots from it.</summary>
[Title( "Modern Warfare 2 AC-130" ), Category( "Modern Warfare 2" ), Icon( "flight" )]
public sealed class Gunship : SupportCraft, IRemoteView
{
	// By the game's own script and the rig that it hangs on
	const float FlyTime = 40, Around = 70, Far = 4566, High = 4212, SideView = 35, UpView = 35, Fill = 0.1f, SendGap = 0.05f;
	static (string Gun, float Reload, float Fov, string Overlay, string Title)[] Guns => [("ac130_105mm_mp", 5, 55, "ac130_overlay_105mm", "105mm"), ("ac130_40mm_mp", 3, 35, "ac130_overlay_40mm", "40mm"), ("ac130_25mm_mp", 1.5f, 20, "ac130_overlay_25mm", "25mm")];

	[Sync( SyncFlags.FromHost )] Vector3 Middle { get; set; }
	[Sync( SyncFlags.FromHost )] TimeUntil Ends { get; set; }
	/// <summary>Where it was at first on its way around.</summary>
	[Sync( SyncFlags.FromHost )] float Start { get; set; }
	[Sync( SyncFlags.FromHost )] bool Goes { get; set; }

	TimeSince _sinceLeave;
	Vector3 _from;
	// On the computer of whoever shoots
	Angles _aim;
	int _gun;
	readonly int[] _clips = [-1, -1, -1];
	readonly TimeUntil[] _loads = [0, 0, 0];
	TimeUntil _nextShot;
	SkinnedModelRenderer _body;
	SoundHandle _hum, _inside;
	RealTimeSince _sinceTalk = 0;

	protected override float Health => 1000;
	int _flares = 2;
	internal override bool CanBeLocked => !Goes;
	internal override bool TakesFlare()
	{
		if ( _flares <= 0 ) return false;
		_flares--;
		ShowFlares();
		return true;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowFlares()
	{
		if ( Application.IsDedicatedServer ) return;
		EffectSystem.Play( Scene, EffectSystem.Has( "misc/flares_cobra" ) ? "misc/flares_cobra" : "", WorldPosition + Vector3.Down * 60, Vector3.Down );
		Sounds?.PlayAt( "ac130_flare_burst", WorldPosition );
	}

	protected override float BulletShare => 0;
	protected override (string, int) Prize => ("SPLASHES_DESTROYED_AC130", 200);
	internal override string MapPicture( bool own ) => own ? "compass_objpoint_ac130_friendly" : "compass_objpoint_ac130_enemy";
	internal override float SizeOnMap => 26;

	internal static bool Call( Scene scene, Guid owner, Vector3 middle, int life )
	{
		Make<Gunship>( scene, "AC-130", Streak.Gunship, owner, life, new Transform( middle + new Vector3( Far, 0, High ) ), "ac130_105mm_mp", x => (x.Middle, x.Ends, x.Start) = (middle.WithZ( 0 ), FlyTime, Game.Random.Float( 360 )) );
		return true;
	}

	float Turned => Start + (FlyTime - Ends) / Around * 360;
	/// <summary>It flies with its left side to the middle.</summary>
	Transform Path => new( Middle + Rotation.FromYaw( Turned ).Forward * Far + Vector3.Up * High, Rotation.FromYaw( Turned + 90 ) );

	protected override void OnFixedUpdate()
	{
		if ( IsProxy ) return;
		if ( !Goes && (Ends <= 0 || Match.Current is not { } match || match.BodyOf( Owner, true ) is null) ) Leave();
		if ( Goes && _sinceLeave > 8 ) GameObject.Destroy();
	}

	internal override void Leave()
	{
		if ( Goes ) return;
		(Goes, _sinceLeave) = (true, 0);
	}

	protected override void Fall()
	{
		Blow( "explosions/aerial_explosion_ac130_coop", "ac130_going_down", WorldPosition );
		GameObject.Destroy();
	}

	protected override void OnStart()
	{
		_ = show();
		async Task show() => _body = await Appear( "vehicle_ac130_low_mp" );
	}

	protected override void OnUpdate()
	{
		if ( !Goes )
		{
			WorldTransform = Path;
			_from = WorldPosition;
		}
		else WorldPosition += WorldRotation.Forward * 1200 * Time.Delta;
		if ( Sounds is not { } sounds ) return;
		_hum ??= sounds.StartAt( "veh_ac130_ext_dist", WorldPosition );
		if ( _hum.IsValid() ) _hum.Position = WorldPosition;
		if ( _body.IsValid() ) _body.RenderType = IsManned && Owner == Match.MyId ? ModelRenderer.ShadowRenderType.ShadowsOnly : ModelRenderer.ShadowRenderType.On;
	}

	protected override void OnPreRender()
	{
		var spin = Rotation.FromRoll( RealTime.Now * 1400 % 360 );
		Turn( _body, ("prop_l_1", spin), ("prop_l_2", spin), ("prop_r_1", spin), ("prop_r_2", spin) );
	}

	protected override void OnDestroy()
	{
		_hum?.Stop( 0.5f );
		_inside?.Stop( 0.3f );
	}

	// For whoever sits at the screen

	public bool IsManned => !Goes && Ends > 0;
	/// <summary>Straight at the middle of the map.</summary>
	Angles Rest => new( MathF.Atan2( High, Far ).RadianToDegree(), Turned + 180, 0 );
	Transform IRemoteView.Eye => new( Path.Position + Rotation.FromYaw( Turned + 180 ).Forward * 80 + Vector3.Up * 32, (Rest + _aim).ToRotation() );
	float IRemoteView.Fov => Guns[_gun].Fov;
	string[] IRemoteView.Overlays => [Guns[_gun].Overlay, "ac130_overlay_grain"];
	string IRemoteView.Status => $"{Guns[_gun].Title}   {(_loads[_gun] > 0 ? "RELOADING" : Math.Max( 0, _clips[_gun] ))}";
	float? IRemoteView.Left => MathF.Max( 0, Ends );

	void IRemoteView.Steer( in RemoteKeys keys )
	{
		if ( Mount is not { } mount || Sounds is not { } sounds ) return;
		if ( _inside is null )
		{
			_inside = sounds.StartFlat( "ambient_ac130_int1" );
			Talk( "plt_rollinin" );
		}
		float slow = Guns[_gun].Fov / 65;
		_aim = new( Math.Clamp( _aim.pitch + keys.Look.pitch * slow, -UpView, UpView ), Math.Clamp( _aim.yaw + keys.Look.yaw * slow, -SideView, SideView ), 0 );
		if ( keys.Step != 0 )
		{
			_gun = (_gun + keys.Step + Guns.Length) % Guns.Length;
			sounds.PlayFlat( "ac130_weapon_switch" );
		}
		for ( int i = 0; i < Guns.Length; i++ ) if ( _clips[i] <= 0 && _loads[i] ) _clips[i] = mount.WeaponOf( Guns[i].Gun )?.ClipSize ?? 1;
		if ( !keys.Fires || _loads[_gun] > 0 || _clips[_gun] <= 0 || !_nextShot || mount.WeaponOf( Guns[_gun].Gun ) is not { } gun ) return;
		_nextShot = MathF.Max( Fill, gun.FireTime );
		sounds.PlayFlat( Guns[_gun].Gun.Replace( "_mp", "_fire" ) );
		Scene.Camera?.AddPunch( new Angles( Game.Random.Float( -0.2f, 0.2f ), Game.Random.Float( -0.2f, 0.2f ), 0 ) * (3 - _gun), 8, 0.7f );
		var eye = ((IRemoteView)this).Eye;
		Fire( _gun, eye.Position, eye.Rotation.Forward );
		if ( --_clips[_gun] > 0 ) return;
		_loads[_gun] = Guns[_gun].Reload;
		sounds.PlayFlat( _gun == 2 ? null : Guns[_gun].Gun.Replace( "_mp", "_reload" ) );
		if ( _gun == 0 ) Talk( "gnr_gunready1", Guns[0].Reload );
	}

	[Rpc.Host]
	void Fire( int gun, Vector3 from, Vector3 way )
	{
		if ( (Rpc.Caller?.Id ?? Match.MyId) != Owner || Goes || gun < 0 || gun >= Guns.Length || from.Distance( WorldPosition ) > 1500 ) return;
		SupportRound.Launch( Scene, Guns[gun].Gun, from, way.Normal, Match.Current?.BodyOf( Owner ), GameObject, Streak.Gunship, Life );
	}

	/// <summary>The crew says something about a good shot.</summary>
	internal void Praise()
	{
		if ( _sinceTalk > 3 ) Talk( Game.Random.FromArray( new[] { "fco_goodkill", "fco_directhits", "fco_iseepieces", "fco_yougothim", "fco_goodkill" } ) );
	}

	async void Talk( string line, float wait = 0 )
	{
		_sinceTalk = -wait;
		if ( wait > 0 ) await GameTask.DelaySeconds( wait );
		if ( this.IsValid() && Match.Current is { } match ) Sounds?.PlayFlat( match.CrewLine( $"ac130_{line}" ) );
	}
}
