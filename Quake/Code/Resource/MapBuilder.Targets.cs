using System;

namespace Quake;

partial class MapBuilder
{
	private readonly bool copperCampaign = PakDir.Equals( "qbj", StringComparison.OrdinalIgnoreCase )
		|| PakDir.Equals( "copper", StringComparison.OrdinalIgnoreCase ) || Host.FileExists( PakDir, "copper.fgd" );
	private readonly List<Action> wiring = [];
	private readonly Dictionary<string, List<Component>> removals = new( StringComparer.Ordinal );
	private readonly Dictionary<string, List<(Component Target, string Method, bool PassUser)>> inputs = new( StringComparer.Ordinal );

	private void RegisterRemoval( string name, Component target )
	{
		if ( string.IsNullOrEmpty( name ) || !target.IsValid() ) return;
		if ( !removals.TryGetValue( name, out var list ) ) removals[name] = list = [];
		list.Add( target );
	}

	private void RegisterInput( string name, Component target, string method, bool passUser = false )
	{
		if ( string.IsNullOrEmpty( name ) ) return;
		if ( !inputs.TryGetValue( name, out var list ) ) inputs[name] = list = [];
		list.Add( (target, method, passUser) );
	}

	private void Wire( BSP.Entity entity, Action<Doo> assign, float travelTime = 0, bool includeDelay = true )
	{
		string[] extra = null;
		if ( copperCampaign )
		{
			var second = entity.GetString( "target2" );
			var third = entity.GetString( "target3" );
			var fourth = entity.GetString( "target4" );
			if ( second is not null || third is not null || fourth is not null ) extra = [second, third, fourth];
		}
		float delay = includeDelay ? MathF.Max( 0, entity.GetFloat( "delay" ) ) : 0;
		Wire( entity.GetString( "target" ), entity.GetString( "killtarget" ), travelTime + delay,
			assign, entity.TypeName == "item_hornofconjuring", extra );
	}

	private void Wire( string name, string kill, float delay, Action<Doo> assign, bool conjure = false, string[] extra = null )
	{
		if ( string.IsNullOrEmpty( name ) && string.IsNullOrEmpty( kill ) && extra is null ) return;
		wiring.Add( () =>
		{
			var blocks = new List<Doo.Block>();
			if ( kill is not null && removals.TryGetValue( kill, out var victims ) )
			{
				foreach ( var victim in victims )
				{
					victim.GameObject.NetworkMode = NetworkMode.Object;
					blocks.Add( Invoke( victim, nameof( victim.DestroyGameObject ) ) );
				}
			}
			if ( string.IsNullOrEmpty( kill ) || machineCampaign || mg3Campaign || copperCampaign || arcaneDimensions )
			{
				AddInputs( blocks, name, kill, conjure );
				if ( extra is not null )
					foreach ( var target in extra ) AddInputs( blocks, target, kill, conjure );
			}
			if ( blocks.Count == 0 ) return;
			if ( delay > 0 ) blocks.Insert( 0, new Doo.DelayBlock { Seconds = new Doo.LiteralExpression { LiteralValue = delay } } );
			assign( new Doo { Body = blocks } );
		} );
	}

	private void AddInputs( List<Doo.Block> blocks, string name, string kill, bool conjure )
	{
		if ( string.IsNullOrEmpty( name ) || ((copperCampaign || arcaneDimensions) && name == kill) || !inputs.TryGetValue( name, out var targets ) ) return;
		foreach ( var target in targets )
			blocks.Add( conjure && target.Target is Mods.Hipnotic.Spawner
				? Invoke( target.Target, nameof( Mods.Hipnotic.Spawner.Conjure ), true )
				: Invoke( target.Target, target.Method, target.PassUser ) );
	}

	private static Doo.InvokeBlock Invoke( Component component, string member, bool passUser = false )
	{
		var method = Game.TypeLibrary.GetType( component.GetType() ).GetMethod( member );
		return new Doo.InvokeBlock
		{
			InvokeType = Doo.InvokeType.Member,
			TargetComponent = new Doo.TargetComponent
			{
				Type = Doo.TargetComponent.TargetType.Direct,
				ComponentValue = component
			},
			Member = $"{method.DeclaringType.FullName}.{method.Name}",
			Arguments = passUser ? [new Doo.VariableExpression { VariableName = "user" }] : null
		};
	}
}
