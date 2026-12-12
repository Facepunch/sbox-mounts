namespace GoldSrc.Maps;

public sealed class WallCharger : MapEntity, Component.IPressable, IRemainingCount
{
	[Property] public bool Armour { get; set; }
	[Property] public SoundEvent StartSound { get; set; }
	[Property] public SoundEvent LoopSound { get; set; }
	[Property] public SoundEvent DenySound { get; set; }
	[Property] public int Juice { get; set; } = -1;

	int IRemainingCount.Remaining
	{
		get => Juice;
		set
		{
			Juice = value;
			SetFrame( Juice == 0 ? 1 : 0 );
		}
	}

	private TimeUntil _nextCharge, _nextSound, _off;
	private int _stage;
	private TimeUntil? _refill;
	private int Capacity => SuitItem.Skill switch { <= 1 => Armour ? 75 : 50, 2 => Armour ? 50 : 40, _ => Armour ? 35 : 25 };
	private SoundHandle _loop;

	internal static WallCharger Create( MapBuilder map, GameObject brush, bool armour )
	{
		var charger = brush.AddComponent<WallCharger>();
		charger.Armour = armour;
		var volume = armour ? 0.85f : 1f;
		charger.StartSound = map.BuildSoundEvent( armour ? "items/suitchargeok1.wav" : "items/medshot4.wav", volume );
		charger.LoopSound = map.BuildSoundEvent( armour ? "items/suitcharge1.wav" : "items/medcharge4.wav", volume );
		charger.DenySound = map.BuildSoundEvent( armour ? "items/suitchargeno1.wav" : "items/medshotno1.wav", volume );
		return charger;
	}

	protected override void OnStart()
	{
		if ( Juice < 0 ) Juice = Capacity;
	}

	bool IPressable.Press( IPressable.Event e ) => UseBy( e.Source.GameObject );
	bool IPressable.Pressing( IPressable.Event e ) => UseBy( e.Source.GameObject );
	public override void Trigger( GameObject activator = null ) => UseBy( activator );
	public override void TurnOff( GameObject activator = null ) => UseBy( activator );

	private bool UseBy( GameObject activator )
	{
		if ( !Networking.IsHost || !activator.IsValid() ) return false;
		var player = activator.GetComponentInParent<PlayerController>();
		if ( !player.IsValid() || MapState.PlayerVitals( player ) is not {} vitals ) return false;
		if ( Juice == 0 || !player.GetComponent<HevSuit>().IsValid() )
		{
			if ( Juice == 0 )
			{
				SetFrame( 1 );
				SwitchOff();
			}
			if ( _nextSound <= 0 )
			{
				if ( DenySound is not null ) Sound.Play( DenySound, WorldPosition );
				_nextSound = 0.62f;
			}
			return true;
		}

		_off = 0.25f;
		if ( _nextCharge > 0 ) return true;
		_nextCharge = 0.1f;
		if ( _stage == 0 )
		{
			if ( StartSound is not null ) Sound.Play( StartSound, WorldPosition );
			_nextSound = 0.56f;
			_stage = 1;
		}
		else if ( _stage == 1 && _nextSound <= 0 )
		{
			if ( LoopSound is not null ) _loop = Sound.Play( LoopSound, WorldPosition );
			_stage = 2;
		}

		if ( Armour ? vitals.Armour >= 100 : vitals.Health <= 0 || vitals.Health >= vitals.MaxHealth ) return true;
		if ( Armour ) vitals.Armour = System.Math.Min( 100, vitals.Armour + 1 );
		else vitals.Health = System.Math.Min( vitals.MaxHealth, vitals.Health + 1 );
		Juice--;
		return true;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		if ( _stage != 0 && _off <= 0 ) SwitchOff();
		if ( _refill is not { } refill || refill > 0 ) return;

		_refill = null;
		Juice = Capacity;
		SetFrame( 0 );
		if ( !Armour && StartSound is not null ) Sound.Play( StartSound, WorldPosition );
	}

	private void SetFrame( int frame )
	{
		if ( GetComponent<BrushAppearance>() is { } appearance ) appearance.Frame = frame;
	}

	private void SwitchOff()
	{
		_loop?.Stop();
		_stage = 0;
		if ( Juice == 0 && !MapState.SoloCampaign ) _refill = Armour ? 30f : 60f;
	}
	protected override void OnDisabled()
	{
		_loop?.Stop();
		_stage = 0;
	}
}
