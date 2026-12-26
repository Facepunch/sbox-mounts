namespace BlackOps2;

// Grenades and Monkey Bombs. The one who throws decides when, the host does the rest
public sealed partial class ZombiesMode
{
	internal const string LethalKey = "drop", TacticalKey = "Slot4";
	const float ThrowSlack = 0.25f, HandReach = 16;

	/// <summary>How many grenades everyone has, which kind, and how many Monkey Bombs.</summary>
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, int> Lethals { get; set; } = new();
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, int> LethalKinds { get; set; } = new();
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, int> Monkeys { get; set; } = new();

	Throwable LethalOf( PlayerController player ) => (Throwable)LethalKinds.GetValueOrDefault( IdOf( player ) );
	int CountOf( PlayerController player, Throwable what ) => what == Throwable.Claymore ? Claymores.GetValueOrDefault( IdOf( player ) ) : what == Throwable.Monkey ? Monkeys.GetValueOrDefault( IdOf( player ) ) : LethalOf( player ) == what ? Lethals.GetValueOrDefault( IdOf( player ) ) : 0;

	/// <summary>Give someone as many as they can carry.</summary>
	void GiveAll( PlayerController player, Throwable what )
	{
		var id = IdOf( player );
		if ( what == Throwable.Monkey )
		{
			Monkeys[id] = Throwables.MostOf( what );
			return;
		}
		if ( what == Throwable.Claymore )
		{
			Claymores[id] = Throwables.MostOf( what );
			return;
		}
		LethalKinds[id] = (int)what;
		Lethals[id] = Throwables.MostOf( what );
	}

	void RefillGrenades( PlayerController player )
	{
		GiveAll( player, LethalOf( player ) );
		if ( Monkeys.ContainsKey( IdOf( player ) ) ) GiveAll( player, Throwable.Monkey );
		if ( Claymores.ContainsKey( IdOf( player ) ) ) GiveAll( player, Throwable.Claymore );
	}

	void LoseGrenades( Guid id )
	{
		Lethals.Remove( id );
		LethalKinds.Remove( id );
		Monkeys.Remove( id );
		Claymores.Remove( id );
		Claymore.Clear( Scene, id );
	}

	void ForgetGrenades()
	{
		Lethals.Clear();
		LethalKinds.Clear();
		Monkeys.Clear();
		Claymores.Clear();
		Claymore.Clear( Scene );
		foreach ( var grenade in Scene.GetAllComponents<Grenade>().ToArray() ) grenade.GameObject.Destroy();
	}

	/// <summary>Every round brings a few, up to two, three or four by how many there were.</summary>
	void AwardGrenades()
	{
		if ( !ClassicRules ) return;
		AwardClaymores();
		foreach ( var player in Alive( Scene ) )
		{
			int count = Lethals.GetValueOrDefault( IdOf( player ) );
			Lethals[IdOf( player )] = Math.Min( Throwables.MostOf( LethalOf( player ) ), 2 + Math.Min( count, 2 ) );
		}
	}

	/// <param name="fuse">Seconds that are left.</param>
	[Rpc.Host]
	static void Toss( PlayerController player, int kind, Vector3 way, float fuse )
	{
		var what = (Throwable)kind;
		if ( Current is not { } mode || !player.IsValid() || Rpc.Caller is { } caller && player.Network.Owner is { } owner && owner != caller ) return;
		if ( what == Throwable.Claymore || IsDown( player ) || mode.CountOf( player, what ) <= 0 || Mount?.GetBlade( Throwables.NameOf( what ) )?.Weapon is not { } weapon || way.IsNearlyZero() ) return;
		var counts = what == Throwable.Monkey ? mode.Monkeys : mode.Lethals;
		if ( !HasFreeAmmo( player ) ) counts[IdOf( player )]--;
		way = way.Normal;
		var eye = player.EyeTransform.Position;
		var hand = player.Scene.Trace.Ray( eye, eye + way * HandReach ).Radius( 3 ).IgnoreGameObjectHierarchy( player.GameObject ).WithoutTags( "trigger", "playerclip" ).Run().EndPosition;
		Grenade.Throw( player.Scene, what, player.GameObject, hand, way * weapon.ProjectileSpeed + Vector3.Up * weapon.ProjectileLift, Math.Clamp( fuse, 0, weapon.FuseTime ) );
	}

	/// <summary>Let the others see someone's arms move.</summary>
	[Rpc.Broadcast]
	static void ShowThrow( PlayerController player, int what, bool lets )
	{
		if ( !player.IsValid() || Rpc.Caller is { } caller && player.Network.Owner is { } owner && owner != caller || Mount?.GetBlade( Throwables.NameOf( (Throwable)what ) )?.Weapon is not { } weapon ) return;
		player.GetComponent<SoldierBody>()?.Throw( lets, lets ? 0 : weapon.HoldTime );
		if ( !lets ) return;
		if ( Current?.Me == player ) Mount.Sounds?.PlayFlat( weapon.FireSoundPlayer ?? weapon.FireSound );
		else Mount.Sounds?.Play( weapon.FireSound, player.GameObject, Vector3.Up * 50 );
	}

	Throwable? _throwing;
	HandsView _throwView;
	TimeSince _sincePin, _sinceLetGo;
	bool _letsGo, _tossed, _lethalHeld, _tacticalHeld;

	/// <summary>Pull the pin when the key goes down, and throw when it comes up.</summary>
	void ReadThrow( PlayerController me, Gun held, bool down )
	{
		bool lethal = Input.Down( LethalKey ), tactical = Input.Down( TacticalKey );
		var (lethalBefore, tacticalBefore) = (_lethalHeld, _tacticalHeld);
		(_lethalHeld, _tacticalHeld) = (lethal, tactical);
		if ( _throwing is not { } what )
		{
			if ( down || HandsView.IsBusy( me ) || held is { IsKnifing: true } or { IsDiving: true } ) return;
			if ( lethal && !lethalBefore ) StartThrow( me, held, LethalOf( me ) );
			else if ( tactical && !tacticalBefore ) StartThrow( me, held, Throwable.Monkey );
			return;
		}
		if ( Mount?.GetBlade( Throwables.NameOf( what ) )?.Weapon is not { } weapon || down || !_tossed && !_throwView.IsValid() )
		{
			if ( _throwView.IsValid() ) HandsView.PutAway();
			_throwing = null;
			return;
		}
		if ( _tossed )
		{
			if ( !_throwView.IsValid() ) _throwing = null;
			return;
		}
		float left = weapon.Cooks ? weapon.FuseTime - _sincePin : weapon.FuseTime;
		if ( !_letsGo && _sincePin >= weapon.HoldTime && !(what == Throwable.Monkey ? tactical : lethal) )
		{
			_letsGo = true;
			_sinceLetGo = 0;
			_throwView.Go( GunAction.Fire );
			ShowThrow( me, (int)what, true );
		}
		// Whoever waits too long still has it in their hand
		if ( left > 0 && (!_letsGo || _sinceLetGo < weapon.ThrowDelay) ) return;
		_tossed = true;
		Toss( me, (int)what, me.EyeTransform.Forward, left );
		if ( !_letsGo ) HandsView.PutAway();
	}

	void StartThrow( PlayerController me, Gun held, Throwable what )
	{
		if ( CountOf( me, what ) <= 0 || Mount?.GetBlade( Throwables.NameOf( what ) ) is not { } kind || HandsView.Show( me, kind, GunAction.PullPin, holds: true ) is not { } view ) return;
		held?.MakeWay();
		(_throwing, _throwView, _letsGo, _tossed) = (what, view, false, false);
		_sincePin = 0;
		ShowThrow( me, (int)what, false );
	}

	const float GrenadeSize = 30, GrenadeStep = 17, MonkeySize = 34, GrenadeBottom = 10;

	/// <summary>One picture for each that is left, under the ammo.</summary>
	void DrawGrenades( Painter hud, GameMount mount, PlayerController me, float edge, float bottom, float unit )
	{
		float x = edge;
		if ( !Restricts && CountOf( me, Throwable.Claymore ) > 0 )
		{
			DrawMines( hud, mount, me, new Vector2( x - MineAway * unit, bottom - (GrenadeBottom + MineSize / 2) * unit ), unit );
			x -= (MineSize + 10) * unit;
		}
		foreach ( var (what, size, step) in new[] { (LethalOf( me ), GrenadeSize, GrenadeStep), (Throwable.Monkey, MonkeySize, MonkeySize * 0.7f) } )
		{
			int count = CountOf( me, what );
			if ( count <= 0 ) continue;
			for ( int i = 0; i < count; i++ )
				Picture( hud, mount, Throwables.IconOf( what ), new Rect( x - (size + i * step) * unit, bottom - (GrenadeBottom + size) * unit, size * unit, size * unit ), Color.White );
			x -= (size + (count - 1) * step + 10) * unit;
		}
	}
}
