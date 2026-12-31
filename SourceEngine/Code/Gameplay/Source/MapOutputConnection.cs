namespace Source1;

/// <summary>One BSP output connection, including every entity matched by its target name.</summary>
public sealed class MapOutputConnection
{
	public int Remaining { get; set; } = -1;
	public float Delay { get; set; }
	public Doo Action { get; set; }
	public MapEventQueue Queue { get; set; }

	internal void Fire( Component sender, GameObject user, string value = null )
	{
		if ( Remaining == 0 ) return;
		if ( Remaining > 0 ) Remaining--;
		if ( Queue.IsValid() ) Queue.Schedule( this, sender, user, value );
		else Dispatch( sender, Action, user, value );
	}

	internal static void Dispatch( Component sender, Doo action, GameObject user, string value )
	{
		sender.RunDoo( action, context =>
		{
			context.SetArgument( "user", user.IsValid() ? user : null );
			if ( value is not null ) context.SetArgument( "value", value );
		} );
	}
}

/// <summary>Each AddOutput input installs an independent copy of a precompiled connection.</summary>
[Hide]
public sealed class AddedMapOutput : Component
{
	[Property] public MapOutputConnection Template { get; set; }
	readonly List<MapOutputConnection> _installed = [];

	public void Install()
	{
		if ( Template is null ) return;
		_installed.Add( new MapOutputConnection
		{
			Action = Template.Action, Remaining = Template.Remaining, Delay = Template.Delay, Queue = Template.Queue
		} );
	}

	public void Fire( GameObject user, string value )
	{
		// Installation during dispatch takes effect on the next event.
		var count = _installed.Count;
		for ( int i = 0; i < count; i++ ) _installed[i].Fire( this, user, value );
		_installed.RemoveAll( c => c.Remaining == 0 );
	}
}

/// <summary>Stores finite fire counts for entities whose native events are Doos.</summary>
public sealed class LimitedMapOutputs : Component
{
	[Property] public List<MapOutputConnection> Connections { get; set; } = [];

	public void Fire( int index, GameObject user, string value ) => Connections[index].Fire( this, user, value );
}

/// <summary>BSP events fire in simulation time, in Hammer order for equal delays.</summary>
[Hide]
public sealed class MapEventQueue : Component
{
	readonly List<(float Due, Component Sender, Doo Action, GameObject User, string Value)> _events = [];

	internal void Schedule( MapOutputConnection connection, Component sender, GameObject user, string value )
	{
		var due = Time.Now + connection.Delay;
		var index = _events.Count;
		while ( index > 0 && _events[index - 1].Due > due ) index--;
		_events.Insert( index, (due, sender, connection.Action, user, value) );
	}

	internal void Cancel( Component sender ) => _events.RemoveAll( e => e.Sender == sender );

	protected override void OnFixedUpdate()
	{
		// As in CEventQueue, bound the work from zero-delay relay loops.
		// Excess events retain their order for the next simulation step.
		const int maxEventsPerStep = 100;
		for ( int i = 0; i < maxEventsPerStep && _events.Count > 0 && _events[0].Due <= Time.Now; ++i )
		{
			var next = _events[0];
			_events.RemoveAt( 0 );
			MapOutputConnection.Dispatch( this, next.Action, next.User, next.Value );
		}
	}
}
