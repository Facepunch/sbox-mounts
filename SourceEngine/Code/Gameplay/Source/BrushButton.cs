namespace Source1;

/// <summary>Source func_button distinguishes using the button from reaching either end of its travel.</summary>
[Hide]
public sealed class BrushButton : Component, Component.IPressable, IMapInput, IMapOutputs
{
	[Property] public Vector3 Travel { get; set; }
	[Property] public float Speed { get; set; }
	[Property] public float Wait { get; set; }
	[Property] public bool Toggle { get; set; }
	[Property, Sync( SyncFlags.FromHost )] public bool Locked { get; set; }
	[Property] public SoundEvent Sound { get; set; }
	[Property] public Doo OnPressed { get; set; }
	[Property] public Doo OnUseLocked { get; set; }
	[Property] public Doo OnIn { get; set; }
	[Property] public Doo OnOut { get; set; }

	enum State { Out, Pressing, In, Returning }
	State state;
	Vector3 home;
	GameObject activator;
	TimeUntil reset, nextLockedUse;

	void IMapOutputs.Wire( System.Func<string, bool, Doo> output )
	{
		OnPressed = output( "OnPressed", true );
		OnUseLocked = output( "OnUseLocked", true );
		OnIn = output( "OnIn", true );
		OnOut = output( "OnOut", true );
	}

	Doo.Block IMapInput.BuildInput( string input, string parameter, bool hasUser ) => input.ToLowerInvariant() switch
	{
		"lock" => this.Call( nameof( Lock ) ),
		"unlock" => this.Call( nameof( Unlock ) ),
		_ => null
	};

	public void Lock() => Locked = true;
	public void Unlock() => Locked = false;

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => Locked
		? new IPressable.Tooltip( "Locked", "lock", null )
		: new IPressable.Tooltip( "Press", "touch_app", null );

	bool IPressable.Press( IPressable.Event e )
	{
		Use( e.Source.GameObject );
		return true;
	}

	[Rpc.Host]
	void Use( GameObject user )
	{
		if ( !user.IsValid() || state is State.Pressing or State.Returning ) return;
		if ( Locked )
		{
			if ( !nextLockedUse ) return;
			nextLockedUse = 0.5f;
			RunDoo( OnUseLocked, c => c.SetArgument( "user", user ) );
			return;
		}
		if ( state == State.In && !Toggle ) return;

		activator = user;
		if ( state == State.Out ) home = LocalPosition;
		state = state == State.Out ? State.Pressing : State.Returning;
		RunDoo( OnPressed, c => c.SetArgument( "user", user ) );
		if ( Sound is not null ) PlaySound();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlaySound() => GameObject.PlaySound( Sound );

	protected override void OnFixedUpdate()
	{
		if ( state == State.Out ) return;
		if ( state == State.In )
		{
			if ( Toggle || Wait < 0 || !reset ) return;
			state = State.Returning;
		}

		var pressing = state == State.Pressing;
		var end = pressing ? home + Travel : home;
		if ( Travel != Vector3.Zero )
		{
			LocalPosition = LocalPosition.MoveTowards( end, Speed * Time.Delta );
			if ( LocalPosition != end ) return;
		}

		state = pressing ? State.In : State.Out;
		if ( pressing ) reset = Wait;
		RunDoo( pressing ? OnIn : OnOut, c => c.SetArgument( "user", activator ) );
	}
}
