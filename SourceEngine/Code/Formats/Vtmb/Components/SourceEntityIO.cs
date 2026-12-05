using System;
using Door = Sandbox.Mapping.Door;
using Button = Sandbox.Mapping.Button;

namespace Source1.Vtmb;

/// <summary>
/// A map entity's name and outputs, for the entities the mount gives behaviour (doors, buttons, movers, rotators).
/// Outputs fire as Bloodlines' did: a door fires <c>OnOpen</c> as it starts opening and <c>OnFullyOpen</c> when it gets
/// there (<c>OnClose</c>/<c>OnFullyClosed</c> the other way); a button fires <c>OnPressed</c> and <c>OnIn</c> when pushed in and
/// <c>OnOut</c> when it comes back. Each connection sends its input after its delay to every entity of that name
/// through <see cref="Fire"/>, which game code can call too.
/// <para>
/// Only the inputs of entities the mount builds are understood (see <see cref="Accept"/>), plus <c>TurnOn</c>,
/// <c>TurnOff</c>, <c>Toggle</c> and <c>SetPattern</c> on named lights, which <see cref="SourceLightStyles"/> handles.
/// Connections to anything else (logic_relay, scripts) do nothing.
/// </para>
/// </summary>
[Hide]
public sealed class SourceEntityIO : Component
{
	/// <summary>One <c>"target,input,parameter,delay,times"</c> output of the entity.</summary>
	public struct Connection
	{
		public string Output { get; set; }
		public string Target { get; set; }
		public string Input { get; set; }
		public string Parameter { get; set; }
		public float Delay { get; set; }
		/// <summary>How many more times it fires, or -1 for always.</summary>
		public int Times { get; set; }
	}

	[Property] public string TargetName { get; set; }
	[Property] public List<Connection> Connections { get; set; } = [];

	private Door _door;
	private Button _button;
	private Door.DoorState? _doorState;
	private bool? _buttonOn;

	private readonly record struct Pending( Scene Scene, float Time, string Target, string Input, string Parameter, GameObject Activator );
	private static readonly List<Pending> _pending = [];
	private static readonly List<Pending> _due = [];

	protected override void OnUpdate()
	{
		if ( !_door.IsValid() )
			_door = GetComponent<Door>();
		if ( !_button.IsValid() )
			_button = GetComponent<Button>();

		if ( _door.IsValid() )
		{
			var state = _door.State;
			if ( _doorState is { } previous && previous != state )
			{
				var output = state switch
				{
					Door.DoorState.Opening => "OnOpen",
					Door.DoorState.Open => "OnFullyOpen",
					Door.DoorState.Closing => "OnClose",
					Door.DoorState.Closed => "OnFullyClosed",
					_ => null
				};
				if ( output is not null )
					FireOutput( output );
			}
			_doorState = state;
		}

		if ( _button.IsValid() )
		{
			var on = _button.IsOn;
			if ( _buttonOn is { } previous && previous != on )
			{
				if ( on )
				{
					FireOutput( "OnPressed" );
					FireOutput( "OnIn" );
				}
				else
					FireOutput( "OnOut" );
			}
			_buttonOn = on;
		}

		RunPending();
	}

	/// <summary>Sends every connection of <paramref name="output"/>, counting down the ones that fire a set number of times.</summary>
	public void FireOutput( string output, GameObject activator = null )
	{
		for ( int i = 0; i < Connections.Count; i++ )
		{
			var connection = Connections[i];
			if ( !string.Equals( connection.Output, output, StringComparison.OrdinalIgnoreCase ) || connection.Times == 0 )
				continue;
			if ( connection.Times > 0 )
			{
				connection.Times--;
				Connections[i] = connection;
			}

			var target = connection.Target is "!self" or "!caller" ? TargetName ?? "" : connection.Target;
			if ( connection.Delay > 0 )
				_pending.Add( new( Scene, Time.Now + connection.Delay, target, connection.Input, connection.Parameter, activator ) );
			else
				Fire( Scene, target, connection.Input, connection.Parameter, activator );
		}
	}

	private static void RunPending()
	{
		if ( _pending.Count == 0 )
			return;
		_due.Clear();
		for ( int i = _pending.Count - 1; i >= 0; i-- )
		{
			if ( _pending[i].Time > Time.Now )
				continue;
			_due.Add( _pending[i] );
			_pending.RemoveAt( i );
		}

		for ( int i = _due.Count - 1; i >= 0; i-- )
			Fire( _due[i].Scene, _due[i].Target, _due[i].Input, _due[i].Parameter, _due[i].Activator );
	}

	/// <summary>Sends <paramref name="input"/> to every entity named <paramref name="target"/> (<c>*</c> matches any run of characters).</summary>
	public static void Fire( Scene scene, string target, string input, string parameter = null, GameObject activator = null )
	{
		if ( !scene.IsValid() || string.IsNullOrEmpty( target ) || string.IsNullOrEmpty( input ) )
			return;
		foreach ( var entity in scene.GetAllComponents<SourceEntityIO>() )
			if ( Matches( entity.TargetName, target ) )
				entity.Accept( input, parameter, activator );

		var styles = scene.Get<SourceLightStyles>();
		if ( styles.IsValid() )
		{
			switch ( input.ToLowerInvariant() )
			{
				case "turnon": styles.TurnOn( target ); break;
				case "turnoff": styles.TurnOff( target ); break;
				case "toggle": styles.Toggle( target ); break;
				case "setpattern": styles.SetPattern( target, parameter ); break;
			}
		}
	}

	private static bool Matches( string name, string target )
	{
		if ( string.IsNullOrEmpty( name ) )
			return false;
		if ( !target.EndsWith( '*' ) )
			return string.Equals( name, target, StringComparison.OrdinalIgnoreCase );
		return name.StartsWith( target[..^1], StringComparison.OrdinalIgnoreCase );
	}

	/// <summary>Handles an input sent to this entity; inputs it does not know are ignored.</summary>
	public void Accept( string input, string parameter, GameObject activator )
	{
		var door = GetComponent<Door>();
		var button = GetComponent<Button>();
		var rotator = GetComponent<SourceRotator>();
		switch ( input.ToLowerInvariant() )
		{
			case "open" when door.IsValid(): door.Open( activator ); break;
			case "close" when door.IsValid(): door.Close(); break;
			case "toggle" when door.IsValid(): door.Toggle( activator ); break;
			case "lock" when door.IsValid(): door.IsLocked = true; break;
			case "unlock" when door.IsValid(): door.IsLocked = false; break;
			case "press" when button.IsValid(): button.Toggle( activator ); break;
			case "start" when rotator.IsValid(): rotator.Start(); break;
			case "stop" when rotator.IsValid(): rotator.Stop(); break;
			case "toggle" when rotator.IsValid(): rotator.Toggle(); break;
			case "reverse" when rotator.IsValid(): rotator.Reverse(); break;
			case "startforward" when rotator.IsValid(): rotator.Start( 1 ); break;
			case "startbackward" when rotator.IsValid(): rotator.Start( -1 ); break;
			case "setspeed" when rotator.IsValid():
				if ( float.TryParse( parameter, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var fraction ) )
					rotator.SetSpeed( fraction );
				break;
			case "scripthide" or "hide": SetHidden( true ); break;
			case "scriptunhide" or "unhide": SetHidden( false ); break;
		}
	}

	/// <summary>Bloodlines' <c>StartHidden</c>/<c>ScriptHide</c>: neither drawn nor solid.</summary>
	public void SetHidden( bool hidden )
	{
		foreach ( var renderer in GetComponentsInChildren<ModelRenderer>( true ) )
			renderer.Enabled = !hidden;
		foreach ( var collider in GetComponentsInChildren<Collider>( true ) )
			collider.Enabled = !hidden;
	}

	protected override void OnDestroy()
	{
		var scene = Scene;
		_pending.RemoveAll( x => x.Scene == scene && !scene.GetAllComponents<SourceEntityIO>().Any( other => other != this ) );
	}
}

/// <summary>
/// A <c>func_rotating</c> (<c>CFuncRotating</c>): spins about its local yaw, pitch or roll at <see cref="MaxSpeed"/> degrees a
/// second. Starting and stopping ramp the speed every tenth of a second, up by <c>MaxSpeed * Friction</c> and down by half that.
/// </summary>
[Hide]
public sealed class SourceRotator : Component
{
	private const float StepInterval = 0.1f;

	/// <summary>The rotation one degree of spin adds, as angles: yaw by default, roll for X axis, pitch for Y axis, negated when reversed.</summary>
	[Property] public Angles Axis { get; set; } = new( 0, 1, 0 );
	[Property] public float MaxSpeed { get; set; } = 100;
	/// <summary><c>fanfriction / 100</c>, the share of <see cref="MaxSpeed"/> gained each step.</summary>
	[Property] public float Friction { get; set; } = 1;
	/// <summary>Spawn flag 1: starts spinning 1.5 seconds after the map loads.</summary>
	[Property] public bool StartOn { get; set; }

	private float _speed;
	private float _target;
	private float _sinceStep;
	private TimeUntil _startAt;
	private bool _started;

	public bool IsSpinning => _target != 0;

	public void Start( int direction = 0 )
	{
		var sign = direction != 0 ? Math.Sign( direction ) : _target < 0 || (_target == 0 && _speed < 0) ? -1 : 1;
		_target = MaxSpeed * sign;
	}

	public void Stop() => _target = 0;
	public void Toggle() { if ( IsSpinning ) Stop(); else Start(); }
	public void Reverse() => _target = -(_target != 0 ? _target : _speed != 0 ? _speed : MaxSpeed);
	public void SetSpeed( float fraction ) => _target = MaxSpeed * Math.Clamp( fraction, 0, 1 ) * (_target < 0 ? -1 : 1);

	protected override void OnUpdate()
	{
		if ( !_started )
		{
			_started = true;
			_startAt = 1.5f;
		}

		if ( StartOn && _startAt && _target == 0 && _speed == 0 )
		{
			StartOn = false;
			Start();
		}

		_sinceStep += Time.Delta;
		while ( _sinceStep >= StepInterval )
		{
			_sinceStep -= StepInterval;
			Step();
		}

		if ( _speed != 0 )
			LocalRotation *= Rotation.From( Axis * (_speed * Time.Delta) );
	}

	private void Step()
	{
		if ( _speed == _target )
			return;
		var change = MaxSpeed * Friction * (Math.Abs( _target ) > Math.Abs( _speed ) && Math.Sign( _target ) != -Math.Sign( _speed ) ? 1 : 0.5f);
		_speed = _speed < _target ? Math.Min( _speed + change, _target ) : Math.Max( _speed - change, _target );
	}
}
