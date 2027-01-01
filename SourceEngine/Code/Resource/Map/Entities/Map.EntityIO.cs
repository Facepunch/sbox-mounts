using System;

namespace Source1;

partial class MapLoader
{
	private sealed partial class EntityBuilder
	{
		private readonly Dictionary<MapEntity, Component> ioEntities = [];

		public void RegisterEntityIO( MapEntity entity, Component component ) => ioEntities.Add( entity, component );

		private void WireEntityIO()
		{
			WireFilters();
			PrepareAddedOutputs();
			SourceOverlayRenderer[] overlayRenderers = null;
			foreach ( var (entity, component) in ioEntities )
			{
				if ( entity.Get( "OnAwakened" ) is not null && MapWakeOutput.StartsAsleep( component )
					&& BuildOutput( entity, "OnAwakened", true ) is { } awakened )
					component.GameObject.AddComponent<MapWakeOutput>().OnAwakened = awakened;

				if ( component is MovingDoor moving )
				{
					moving.OnOpen = BuildOutput( entity, "OnOpen", true );
					moving.OnClose = BuildOutput( entity, "OnClose", true );
					moving.FullyOpen = BuildOutput( entity, "OnFullyOpen", true );
					moving.FullyClosed = BuildOutput( entity, "OnFullyClosed", true );
					moving.LockedUse = BuildOutput( entity, "OnLockedUse", true );
					moving.BlockedOpening = BuildOutput( entity, "OnBlockedOpening", true );
					moving.BlockedClosing = BuildOutput( entity, "OnBlockedClosing", true );
					moving.UnblockedOpening = BuildOutput( entity, "OnUnblockedOpening", true );
					moving.UnblockedClosing = BuildOutput( entity, "OnUnblockedClosing", true );
				}
				// A single map entity can have distinct output sources (e.g. pickup and damage).
				foreach ( var outputs in component.GetComponents<IMapOutputs>( true ) )
					outputs.Wire( (name, hasUser) => BuildOutput( entity, name, hasUser ) );

				switch ( component )
				{
					case MapScriptedSequence script when entity.Get( "m_iszEntity" ) is { Length: > 0 } actorName:
						script.Actor = ResolveTargets( entity, actorName ).OfType<PropAnimation>().FirstOrDefault();
						break;
					case MapFixedConstraint constraint:
						var first = entity.Get( "attach1" );
						var second = entity.Get( "attach2" );
						// An empty endpoint means the world. A missing named object does not.
						if ( string.IsNullOrEmpty( first ) ) (first, second) = (second, first);
						if ( string.IsNullOrEmpty( first ) ) break;
						constraint.Anchor = ResolveTargets( entity, first ).FirstOrDefault()?.GameObject;
						if ( !string.IsNullOrEmpty( second ) )
						{
							constraint.Other = ResolveTargets( entity, second ).FirstOrDefault()?.GameObject;
							if ( !constraint.Other.IsValid() ) constraint.Anchor = null;
						}
						break;
					case MapPhysicsConverter converter:
						if ( entity.Get( "target" ) is not { Length: > 0 } pattern || entity.Get( "swapmodel" ) is { Length: > 0 } ) break;
						foreach ( var item in ResolveTargets( entity, pattern ) )
						{
							var instance = item.GameObject;
							if ( !instance.Tags.Has( ActivatorFilter.ClassTag + "prop_dynamic" )
								&& !instance.Tags.Has( ActivatorFilter.ClassTag + "prop_dynamic_override" ) ) continue;
							if ( instance.NetworkMode != NetworkMode.Object && instance.Parent == parent ) MakeNetworkRoot( instance );
							converter.Targets.Add( instance );
						}
						break;
					case MapPhysicsExplosion blast:
						if ( entity.Get( "targetentityname" ) is { Length: > 0 } name )
							blast.Targets = ResolveTargets( entity, name ).Select( c => c.GameObject ).Distinct().ToList();
						break;
					case MapTextureToggle toggle:
						var target = entity.Get( "target" );
						var brushes = ResolveTargets( entity, target ).SelectMany( c => c.GetComponents<ModelRenderer>( true ) );
						overlayRenderers ??= World.GetComponentsInChildren<SourceOverlayRenderer>( true ).Where( r => r.Target is not null ).ToArray();
						var overlays = overlayRenderers.Where( r => r.Target.WildcardMatch( target ) );
						toggle.Renderers = brushes.Concat( overlays ).Where( MapTextureToggle.SupportsFrames ).Distinct().ToList();
						break;
					case MapAmbientSound sound when entity.Get( "SourceEntityName" ) is { Length: > 0 } sourceName:
						sound.Source = ResolveTargets( entity, sourceName ).FirstOrDefault()?.GameObject;
						break;
					case TrackNode node:
						node.OnPass = BuildOutput( entity, "OnPass", true );
						node.Next = TrackTarget( entity );
						node.Alternate = TrackTarget( entity, "altpath" );
						if ( node.Alternate is not null ) node.Alternate.Previous ??= node;
						if ( node.Next is not null ) node.Next.Previous ??= node;
						break;
					case TrackTrain train:
						train.StartNode = TrackTarget( entity );
						if ( train.StartNode is not null ) train.WorldPosition = train.PositionAt( train.StartNode );
						break;
					case PlayerTrigger trigger:
						WireTrigger( entity, trigger );
						break;
					case MapRelay relay:
						relay.OnSpawn = BuildOutput( entity, "OnSpawn", true );
						BuildOutput( entity, "OnTrigger", true, relay.OnTrigger );
						break;
					case SourceGlassPane pane:
						pane.OnBreak = BuildOutput( entity, "OnBreak", true );
						break;
					case PropAnimation animation:
						animation.OnAnimationDone = BuildOutput( entity, "OnAnimationDone", false );
						break;
					case LinearMover mover:
						mover.OnFullyOpen = BuildOutput( entity, "OnFullyOpen", true );
						mover.OnFullyClosed = BuildOutput( entity, "OnFullyClosed", true );
						break;
					case PropDoor prop:
						if ( prop.GetComponent<DoorDamage>( true ) is { } damage ) damage.OnBreak = BuildOutput( entity, "OnBreak", true );
						prop.RotationDone = BuildOutput( entity, "OnRotationDone", true );
						break;
				}
			}

			// Wire outputs before capturing any prototypes. A member's origin is
			// relative to the template anchor, even when a maker spawns it elsewhere.
			foreach ( var (entity, component) in ioEntities )
			{
				if ( component is not MapTemplate template ) continue;
				if ( entity.Get( "EntityTemplate" ) is { Length: > 0 } name )
				{
					template.Template = ResolveTargets( entity, name ).OfType<MapTemplate>().FirstOrDefault();
					continue;
				}

				var contents = new GameObject( template.GameObject, false, template.GameObject.Name + " contents" );
				if ( bsp.PlacedTemplateOrigins.TryGetValue( entity, out var origin ) )
					contents.WorldTransform = World.WorldTransform.ToWorld( origin );
				template.Contents = contents;
				var keep = (entity.Integer( "spawnflags" ) & 1) != 0;
				var members = new HashSet<GameObject>();
				foreach ( var (key, memberName) in entity.KeyValues )
				{
					if ( !key.StartsWith( "Template", StringComparison.OrdinalIgnoreCase ) || string.IsNullOrEmpty( memberName ) ) continue;
					foreach ( var member in ResolveTargets( entity, memberName ) )
						members.Add( member.GameObject );
				}

				// Templates can list both a mover and its children, in any order.
				// Capture the hierarchy once so each instance keeps its attachments.
				foreach ( var go in members )
				{
					if ( members.Contains( go.Parent ) ) continue;
					if ( keep )
						go.Clone( contents.WorldTransform.ToLocal( go.WorldTransform ), contents, go.Enabled, go.Name );
					else
						go.SetParent( contents, true );
				}
			}
		}

		TrackNode TrackTarget( MapEntity entity, string key = "target" ) => entity.Get( key ) is { Length: > 0 } name
			? ResolveTargets( entity, name ).OfType<TrackNode>().FirstOrDefault() : null;

		readonly Dictionary<(Component Target, string Parameter), (BspEntityConnection Connection, AddedMapOutput Binding)> _addedOutputs = [];

		// An input can be wired after its recipient's outputs have already
		// been built. Discover the extra connections before compiling either end.
		void PrepareAddedOutputs()
		{
			foreach ( var source in ioEntities.Keys )
			foreach ( var (key, value) in source.KeyValues )
			{
				if ( !key.StartsWith( "On", StringComparison.OrdinalIgnoreCase )
					|| !value.Contains( "AddOutput", StringComparison.OrdinalIgnoreCase ) ) continue;
				var input = BspEntityConnection.Read( key, value );
				if ( !input.Input.Equals( "AddOutput", StringComparison.OrdinalIgnoreCase )
					|| !BspEntityConnection.TryReadAdded( input.Parameter, out var connection ) ) continue;
				foreach ( var target in ResolveTargets( source, input.Target ) )
				{
					var slot = (target, input.Parameter);
					if ( _addedOutputs.ContainsKey( slot ) ) continue;
					var binding = target.GameObject.AddComponent<AddedMapOutput>();
					_addedOutputs.Add( slot, (connection, binding) );
				}
			}
		}

		IEnumerable<(BspEntityConnection Connection, AddedMapOutput Binding)> Connections( MapEntity source, string output )
		{
			foreach ( var (key, value) in source.KeyValues )
				if ( key.Equals( output, StringComparison.OrdinalIgnoreCase ) )
					yield return (BspEntityConnection.Read( output, value ), null);
			if ( _addedOutputs.Count == 0 ) yield break;
			foreach ( var (slot, added) in _addedOutputs )
				if ( slot.Target == ioEntities[source] && added.Connection.Output.Equals( output, StringComparison.OrdinalIgnoreCase ) )
					yield return added;
		}

		internal Doo BuildOutput( MapEntity source, string output, bool hasUser, List<MapOutputConnection> relayOutputs = null )
		{
			var actions = new List<(float Delay, Doo.Block Block)>();
			foreach ( var (connection, binding) in Connections( source, output ) )
			{
				var blocks = new List<Doo.Block>();
				if ( hasUser && connection.Target.Equals( "!activator", StringComparison.OrdinalIgnoreCase ) )
				{
					if ( IsKillInput( connection.Input ) )
						blocks.Add( DestroyObject( MapInputs.User( true ) ) );
					else if ( connection.Input.Equals( "Break", StringComparison.OrdinalIgnoreCase ) )
						blocks.Add( PropInputs.Break( MapInputs.User( true ) ) );
					else if ( ioEntities[source] is TrackNode node && TrackTrain.TryReadSpeed( connection.Input, connection.Parameter, out var speed ) )
						blocks.Add( node.Call( nameof( TrackNode.SetTrainSpeed ), MapInputs.User( true ), new Doo.LiteralExpression { LiteralValue = speed } ) );
				}

				foreach ( var target in ResolveTargets( source, connection.Target ) )
				{
					var action = connection.Input.Equals( "AddOutput", StringComparison.OrdinalIgnoreCase )
						&& _addedOutputs.TryGetValue( (target, connection.Parameter), out var added )
						? added.Binding.Call( nameof( AddedMapOutput.Install ) )
						: BuildInput( target, connection.Input, hasUser, connection.Parameter, ioEntities[source] );
					if ( action is not null ) blocks.Add( action );
					else Log.Trace( $"Input '{connection.Input}' on '{target.GetType().Name}' is not supported by the engine's public Doo methods; omitted." );
				}
				if ( blocks.Count == 0 ) continue;
				// Queued inputs follow the simulation clock and outlive their sending trigger.
				if ( binding is not null )
				{
					binding.Template = new MapOutputConnection
					{
						Action = new Doo { Body = blocks }, Remaining = connection.FireCount, Delay = connection.Delay,
						Queue = owner.Host.UseMapEventQueue || connection.Delay > 0 ? World.GetOrAddComponent<MapEventQueue>() : null
					};
					var fire = binding.Call( nameof( AddedMapOutput.Fire ), MapInputs.User( hasUser ), MapInputs.Value( output ) );
					if ( relayOutputs is null ) actions.Add( (0, fire) );
					else relayOutputs.Add( new MapOutputConnection { Action = new Doo { Body = [fire] } } );
					continue;
				}
				// Zero-delay inputs also join the queue. Nested outputs must run
				// after all siblings of the input that produced them.
				var queued = owner.Host.UseMapEventQueue;
				if ( !queued && relayOutputs is null && connection.FireCount < 0 )
				{
					foreach ( var block in blocks ) actions.Add( (connection.Delay, block) );
					continue;
				}

				if ( !queued && connection.Delay > 0 )
					blocks.Insert( 0, new Doo.DelayBlock { Seconds = new Doo.LiteralExpression { LiteralValue = connection.Delay } } );
				var outputConnection = new MapOutputConnection { Remaining = connection.FireCount, Delay = connection.Delay, Action = new Doo { Body = blocks } };
				if ( queued ) outputConnection.Queue = World.GetOrAddComponent<MapEventQueue>();
				if ( relayOutputs is not null )
				{
					relayOutputs.Add( outputConnection );
					continue;
				}

				var limited = ioEntities[source].GameObject.GetOrAddComponent<LimitedMapOutputs>();
				var index = limited.Connections.Count;
				limited.Connections.Add( outputConnection );
				actions.Add( (0, new Doo.InvokeBlock
				{
					InvokeType = Doo.InvokeType.Member,
					TargetComponent = new Doo.TargetComponent { Type = Doo.TargetComponent.TargetType.Direct, ComponentValue = limited },
					Member = $"{typeof( LimitedMapOutputs ).FullName}.{nameof( LimitedMapOutputs.Fire )}",
					Arguments = [new Doo.LiteralExpression { LiteralValue = index }, MapInputs.User( hasUser ), MapInputs.Value( output )]
				}) );
			}
			if ( actions.Count == 0 ) return null;
			var body = new List<Doo.Block>();
			var elapsed = 0f;
			foreach ( var (delay, block) in actions.OrderBy( action => action.Delay ) )
			{
				if ( delay > elapsed )
					body.Add( new Doo.DelayBlock { Seconds = new Doo.LiteralExpression { LiteralValue = delay - elapsed } } );
				elapsed = delay;
				body.Add( block );
			}
			return new Doo { Body = body };
		}

		private IEnumerable<Component> ResolveTargets( MapEntity source, string name )
		{
			return BspEntityConnection.ResolveTargets( source, name, ioEntities.Keys ).Select( entity => ioEntities[entity] );
		}


		private static bool IsKillInput( string input ) =>
			input.Equals( "Kill", StringComparison.OrdinalIgnoreCase ) || input.Equals( "KillHierarchy", StringComparison.OrdinalIgnoreCase );

		private static Doo.Block DestroyObject( Doo.Expression target ) => new Doo.InvokeBlock
		{
			InvokeType = Doo.InvokeType.Static,
			Member = $"{typeof( Doo.Methods ).FullName}.{nameof( Doo.Methods.GameObjectDestroy )}",
			Arguments = [target]
		};

		private static Doo.Block BuildInput( Component target, string input, bool hasUser, string parameter, Component caller )
		{
			if ( input.Equals( "OpenAwayFrom", StringComparison.OrdinalIgnoreCase ) && target is PropDoor handle )
			{
				return new Doo.InvokeBlock
				{
					InvokeType = Doo.InvokeType.Member,
					TargetComponent = new Doo.TargetComponent { Type = Doo.TargetComponent.TargetType.Direct, ComponentValue = handle },
					Member = $"{typeof( PropDoor ).FullName}.{nameof( PropDoor.OpenAwayFrom )}",
					Arguments = [new Doo.LiteralExpression { LiteralValue = parameter }, MapInputs.User( hasUser ), new Doo.LiteralExpression { LiteralValue = caller.GameObject }]
				};
			}
			if ( target is IMapInput receiver && receiver.BuildInput( input, parameter, hasUser ) is { } action ) return action;
			// Physics props can receive the same skin input as animated props.
			if ( target is Prop or PropDamage or ModelRenderer && input.Equals( "Skin", StringComparison.OrdinalIgnoreCase ) )
			{
				IMapInput animation = target.GameObject.GetOrAddComponent<PropAnimation>();
				return animation.BuildInput( input, parameter, hasUser );
			}
			var attach = input.Equals( "SetParentAttachment", StringComparison.OrdinalIgnoreCase );
			if ( attach || input.Equals( "SetParent", StringComparison.OrdinalIgnoreCase ) || input.Equals( "ClearParent", StringComparison.OrdinalIgnoreCase ) )
			{
				var parent = input.Equals( "ClearParent", StringComparison.OrdinalIgnoreCase ) ? "" : parameter;
				return new Doo.InvokeBlock
				{
					InvokeType = Doo.InvokeType.Static,
					Member = $"{typeof( DoorInputs ).FullName}.{(attach ? nameof( DoorInputs.SetParentAttachment ) : nameof( DoorInputs.SetParent ))}",
					Arguments = [new Doo.LiteralExpression { LiteralValue = target.GameObject }, new Doo.LiteralExpression { LiteralValue = parent }]
				};
			}
			if ( target is MovingBrush && DoorInputs.Build( target, input, parameter ) is { } doorAction ) return doorAction;
			if ( parameter.Length > 0 && !input.Equals( "Shatter", StringComparison.OrdinalIgnoreCase ) ) return null;
			if ( IsKillInput( input ) )
			{
				return DestroyObject( new Doo.LiteralExpression { LiteralValue = target.GameObject } );
			}
			if ( target is ModelPhysics or Prop or PropDamage or ModelRenderer && PropInputs.Build( target, input ) is { } propAction )
				return propAction;
			if ( target is SourceGlassPane )
			{
				var restore = input.Equals( "Restore", StringComparison.OrdinalIgnoreCase );
				Vector3 area = default;
				if ( !restore && !(input.Equals( "Shatter", StringComparison.OrdinalIgnoreCase ) && Vector3.TryParse( parameter, out area )) )
					return null;
				return new Doo.InvokeBlock
				{
					InvokeType = Doo.InvokeType.Member,
					TargetComponent = new Doo.TargetComponent { Type = Doo.TargetComponent.TargetType.Direct, ComponentValue = target },
					Member = $"{typeof( SourceGlassPane ).FullName}.{(restore ? nameof( SourceGlassPane.Restore ) : nameof( SourceGlassPane.ShatterAt ))}",
					Arguments = restore ? null : [new Doo.LiteralExpression { LiteralValue = area }]
				};
			}
			if ( target is not MovingDoor ) return null;
			var method = input.ToLowerInvariant() switch
			{
				"open" => nameof( BrushDoor.Open ),
				"close" => nameof( BrushDoor.Close ),
				"toggle" => nameof( BrushDoor.Toggle ),
				_ => null
			};
			if ( method is null ) return null;
			return new Doo.InvokeBlock
			{
				InvokeType = Doo.InvokeType.Member,
				TargetComponent = new Doo.TargetComponent { Type = Doo.TargetComponent.TargetType.Direct, ComponentValue = target },
				Member = $"{target.GetType().FullName}.{method}",
				Arguments = method == nameof( BrushDoor.Close ) ? null : [MapInputs.User( hasUser )]
			};
		}
	}
}

internal interface IMapInput
{
	Doo.Block BuildInput( string input, string parameter, bool hasUser );
}

internal interface IMapOutputs
{
	void Wire( Func<string, bool, Doo> output );
}

internal static class MapInputs
{
	// A blank parameter forwards the value supplied by the firing output.
	internal static Doo.Expression Parameter( string parameter ) => parameter.Length > 0
		? new Doo.LiteralExpression { LiteralValue = parameter }
		: new Doo.VariableExpression { VariableName = "value" };

	// Capture the value when it fires. The source can change before a queued input runs.
	internal static Doo.Expression Value( string output ) => output.ToLowerInvariant() is
		"outvalue" or "onequalto" or "onnotequalto" or "ongreaterthan" or "onlessthan"
		? new Doo.VariableExpression { VariableName = "value" }
		: new Doo.LiteralExpression { LiteralValue = default };

	internal static Doo.Expression User( bool hasUser ) => hasUser
		? new Doo.VariableExpression { VariableName = "user" }
		: new Doo.LiteralExpression { LiteralValue = default };

	internal static Doo.Block Call( this Component component, string method, params List<Doo.Expression> arguments ) => new Doo.InvokeBlock
	{
		InvokeType = Doo.InvokeType.Member,
		TargetComponent = new Doo.TargetComponent { Type = Doo.TargetComponent.TargetType.Direct, ComponentValue = component },
		Member = $"{component.GetType().FullName}.{method}",
		Arguments = arguments
	};
}
