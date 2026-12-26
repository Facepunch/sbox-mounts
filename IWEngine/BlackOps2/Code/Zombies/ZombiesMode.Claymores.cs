namespace BlackOps2;

// Claymores, which are carried like a gun with a key of their own. Those who have them get two every round
public sealed partial class ZombiesMode
{
	internal const string MineKey = "Slot5";
	const float PickUpReach = 100;

	/// <summary>How many Claymores everyone has with them, for those who own any.</summary>
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, int> Claymores { get; set; } = new();

	static GunKind MineKind => Mount?.GetBlade( Throwables.NameOf( Throwable.Claymore ) );

	void AwardClaymores()
	{
		foreach ( var player in Alive( Scene ) )
			if ( Claymores.ContainsKey( IdOf( player ) ) ) GiveAll( player, Throwable.Claymore );
	}

	[Rpc.Host]
	static void PlantMine( PlayerController player )
	{
		if ( Current is not { } mode || !player.IsValid() || Rpc.Caller is { } caller && player.Network.Owner is { } owner && owner != caller ) return;
		if ( IsDown( player ) || mode.CountOf( player, Throwable.Claymore ) <= 0 || !Claymore.Plant( player, IdOf( player ) ) ) return;
		if ( !HasFreeAmmo( player ) ) mode.Claymores[IdOf( player )]--;
	}

	/// <summary>Whether the player here could take one back.</summary>
	internal bool CanTakeBack( Claymore mine ) => Me is { } me && mine.Owner == IdOf( me ) && mine.IsLive && !IsDown( me ) && Claymores.TryGetValue( mine.Owner, out int count ) && count < Throwables.MostOf( Throwable.Claymore );

	[Rpc.Host]
	internal static void TakeBack( PlayerController player, Claymore mine )
	{
		if ( Current is not { } mode || !player.IsValid() || !mine.IsValid() || Rpc.Caller is { } caller && player.Network.Owner is { } owner && owner != caller ) return;
		var id = IdOf( player );
		if ( IsDown( player ) || mine.Owner != id || !mine.IsLive || mine.WorldPosition.Distance( player.WorldPosition ) > PickUpReach * 1.5f ) return;
		if ( !mode.Claymores.TryGetValue( id, out int count ) || count >= Throwables.MostOf( Throwable.Claymore ) ) return;
		mode.Claymores[id] = count + 1;
		mine.GameObject.Destroy();
		using ( Rpc.FilterInclude( player.Network.Owner ?? Connection.Local ) ) HearPickup();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void HearPickup() => Mount?.Sounds?.PlayFlat( Mount.Sounds.FirstOf( MineKind?.Weapon.RaiseSound, "fly_gear_pull_out" ) );

	enum MineStep { Raise, Hold, Plant, Stand }

	HandsView _mineView;
	MineStep _mineStep;
	TimeSince _sinceMine;
	int _minesLeft;

	/// <summary>One is in the player's hands.</summary>
	bool HoldsMine => _mineView.IsValid();

	/// <summary>Take one out with its key, and put it down with the button that shoots.</summary>
	/// <param name="other">They want to do something else.</param>
	void ReadMine( PlayerController me, Gun held, bool down, bool other )
	{
		bool pressed = Input.Pressed( MineKey );
		if ( !HoldsMine )
		{
			_mineView = null;
			if ( !pressed || other || down || HandsView.IsBusy( me ) || _throwing is not null || held is { IsKnifing: true } or { IsDiving: true } || CountOf( me, Throwable.Claymore ) <= 0 || MineKind is not { } kind ) return;
			if ( HandsView.Show( me, kind, GunAction.FirstRaise, holds: true ) is not { } view ) return;
			if ( _tip?.Kind.Grenade is Throwable.Claymore ) _tip = null;
			held?.MakeWay();
			_mineView = view;
			Step( MineStep.Raise );
			Mount.Sounds?.PlayFlat( kind.Weapon.RaiseSound );
			return;
		}
		if ( MineKind?.Weapon is not { } weapon || down || _mineStep != MineStep.Plant && (pressed || other) )
		{
			StowMine();
			return;
		}
		if ( _mineStep == MineStep.Raise && _sinceMine >= weapon.FirstRaiseTime ) Step( MineStep.Hold );
		if ( _mineStep == MineStep.Hold )
		{
			_mineView.Go( me.GetComponent<SoldierMove>() is { IsSprinting: true } ? GunAction.Sprint : GunAction.Idle, true );
			if ( !Input.Pressed( "attack1" ) || !me.IsOnGround ) return;
			_minesLeft = CountOf( me, Throwable.Claymore ) - (HasFreeAmmo( me ) ? 0 : 1);
			_mineView.Go( _minesLeft > 0 ? GunAction.Fire : GunAction.LastShot, true );
			ShowThrow( me, (int)Throwable.Claymore, true );
			Step( MineStep.Plant );
		}
		else if ( _mineStep == MineStep.Plant && _sinceMine >= weapon.ThrowDelay )
		{
			PlantMine( me );
			_mineStep = MineStep.Stand;
		}
		else if ( _mineStep == MineStep.Stand && _sinceMine >= weapon.FireTime )
		{
			if ( _minesLeft > 0 ) Step( MineStep.Hold );
			else StowMine();
		}
	}

	void Step( MineStep step )
	{
		_mineStep = step;
		_sinceMine = 0;
	}

	void StowMine()
	{
		if ( HoldsMine ) HandsView.PutAway();
		_mineView = null;
	}

	const float MineSize = 40, MineAway = 46;

	/// <summary>In the circle next to the ammo, with how many there are.</summary>
	void DrawMines( Painter hud, GameMount mount, PlayerController me, Vector2 middle, float unit )
	{
		if ( !Claymores.TryGetValue( IdOf( me ), out int count ) ) return;
		var color = Color.White.WithAlpha( count > 0 ? 1 : 0.35f );
		var at = middle + new Vector2( MineAway - MineSize / 2, -MineSize / 2 ) * unit;
		Picture( hud, mount, Throwables.IconOf( Throwable.Claymore ), new Rect( at.x, at.y, MineSize * unit, MineSize * unit ), color );
		Write( hud, mount, $"{count}", at.x + MineSize * unit, at.y + MineSize * unit, 20 * unit, color, 1 );
	}
}
