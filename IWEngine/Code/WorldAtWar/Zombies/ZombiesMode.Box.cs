namespace IWEngine.WorldAtWar;

// The mystery box, on the host. There is only one, however many places it has
public sealed partial class ZombiesMode
{
	internal const float BoxRiseTime = 3.9f, BoxOfferTime = 12, BoxLeaveTime = 3, BoxArriveTime = 1;
	const float BoxCloseTime = 0.6f, BearTime = 2.5f, BoxGoneTime = 5;
	const int BoxCost = 950;
	/// <summary>It never moves before this many guns, and for the first time it always does after so many.</summary>
	const int FewestGuns = 4, MostGunsAtFirst = 8;

	[Sync( SyncFlags.FromHost )] internal int BoxPlace { get; private set; }
	internal BoxState Box { get => (BoxState)SentBox; private set => SentBox = (int)value; }
	// Only the engine's own types can be sent to other players
	[Sync( SyncFlags.FromHost )] int SentBox { get; set; }
	/// <summary>What comes out of it. Nothing is the teddy bear.</summary>
	[Sync( SyncFlags.FromHost )] internal string Prize { get; private set; }
	[Sync( SyncFlags.FromHost )] Guid Buyer { get; set; }

	TimeSince _sinceBox = 100;
	int _pulls, _boxMoves, _boxPaid;

	void ResetBox()
	{
		var boxes = Map?.Layout.Boxes ?? [];
		int first = Array.FindIndex( boxes, x => x.IsFirst );
		// The first map doesn't say, and on others it starts anywhere
		BoxPlace = first >= 0 ? first : boxes.Length > 0 ? Game.Random.Int( 0, boxes.Length - 1 ) : 0;
		(Box, Prize, _pulls, _boxMoves) = (BoxState.Closed, null, 0, 0);
	}

	void GoBox( BoxState state )
	{
		Box = state;
		_sinceBox = 0;
	}

	internal (string Title, int Cost, string Problem)? OfferBox( PlayerController player ) => Box switch
	{
		BoxState.Closed when !HasMagic && Phase != RoundPhase.Off => null,
		BoxState.Closed => ("a random weapon", BoxCost, null),
		BoxState.Offering when IdOf( player ) == Buyer => (Mount?.GetGun( Prize )?.Title ?? "weapon", 0, null),
		_ => null
	};

	/// <summary>Pay for a gun or take it.</summary>
	internal bool UseBox( PlayerController player )
	{
		if ( Box == BoxState.Offering )
		{
			if ( IdOf( player ) != Buyer || Mount?.GetGun( Prize ) is not { } kind ) return false;
			if ( kind.IsGear ? !GiveGear( player, Prize, MostOf( Prize ) ) : Give( player, Prize ) is null ) return false;
			TalkAboutGun( player, Prize );
			GoBox( BoxState.Closing );
			return true;
		}
		if ( Box != BoxState.Closed || PickPrize( player ) is not { } prize ) return false;
		_boxPaid = CostNow( BoxCost );
		_pulls++;
		(Prize, Buyer) = (Moves() ? "" : prize, IdOf( player ));
		GoBox( BoxState.Rising );
		return true;
	}

	/// <summary>Any of the map's guns that someone doesn't have yet.</summary>
	string PickPrize( PlayerController player )
	{
		var names = Map?.Layout.Prizes is { Length: > 0 } own ? own : Mount?.Guns.Where( x => !x.Upgraded && !x.IsPlaceholder ).Select( x => x.Id ).ToArray() ?? [];
		var free = names.Select( NameOf ).Where( x => x is not null && x != Mines && FindGun( player, x ) is null && !(Mount.GetGun( x ).IsGear && SpareAmmo( player, FindItem<Throwable>( player, x ) ) >= MostOf( x )) ).Distinct().ToArray();
		return free.Length > 0 ? Game.Random.FromArray( free ) : null;
	}

	/// <summary>The game's own odds for a teddy bear.</summary>
	bool Moves()
	{
		if ( Map?.Layout.Boxes.Length is not > 1 || Phase == RoundPhase.Off || _pulls <= FewestGuns ) return false;
		if ( _boxMoves == 0 && _pulls >= MostGunsAtFirst ) return true;
		return Game.Random.Int( 1, 100 ) <= (_pulls <= 8 ? 15 : _pulls <= 12 ? 30 : 50);
	}

	void TendBox()
	{
		switch ( Box )
		{
			case BoxState.Rising when _sinceBox > BoxRiseTime:
				GoBox( Prize == "" ? BoxState.Bear : BoxState.Offering );
				if ( Box == BoxState.Bear && Find( Buyer ) is { } loser ) Talk( loser, "vox_box_move", 0, 0 );
				break;
			case BoxState.Offering when _sinceBox > BoxOfferTime:
				GoBox( BoxState.Closing );
				break;
			case BoxState.Closing when _sinceBox > BoxCloseTime:
			case BoxState.Arriving when _sinceBox > BoxArriveTime:
				GoBox( BoxState.Closed );
				break;
			case BoxState.Bear when _sinceBox > BearTime:
				// Nobody pays for a bear
				if ( Points.ContainsKey( Buyer ) ) Points[Buyer] += _boxPaid;
				GoBox( BoxState.Leaving );
				break;
			case BoxState.Leaving when _sinceBox > BoxLeaveTime:
				GoBox( BoxState.Gone );
				break;
			case BoxState.Gone when _sinceBox > BoxGoneTime:
				_boxMoves++;
				_pulls = 0;
				if ( Map?.Layout.Boxes.Length is > 1 and var count ) BoxPlace = (BoxPlace + Game.Random.Int( 1, count - 1 )) % count;
				GoBox( BoxState.Arriving );
				break;
		}
	}
}
