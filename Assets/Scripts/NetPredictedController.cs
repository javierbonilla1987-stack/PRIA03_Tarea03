using System.Collections.Generic;
using Unity.Netcode;
using UnityEditor.PackageManager;
using UnityEngine;
using UnityEngine.InputSystem;


// Evitar componentes duplicados

[DisallowMultipleComponent]


// Componentes necesarios para la sincronización

[RequireComponent(typeof(NetworkObject))]
[RequireComponent(typeof(CharacterMotorCC))]
[RequireComponent(typeof(PlayerInput))]

public sealed class NetPredictedController : NetworkBehaviour
{
    // Configuración de la sincronización en red

    [Header("Configuración de red")]
    [SerializeField] private int snapshotRate = 20;
    [SerializeField] private float reconcilePosError = 0.1f;
    [SerializeField] private int bufferSize = 1024;
    [SerializeField] private int maxReplay = 128;


    // Configuración de la interpolación

    [Header("Interpolación")]
    [SerializeField] private float interpolationDelay = 0.1f;

    [Header("Configuración del ataque")]

    // Distancia máxima para alcanzar al rival

    [SerializeField] private float attackRange = 1.5f;


    // Intensidad del empujón

    [SerializeField] private float attackForce = 8f;


    // Tiempo mínimo entre ataques

    [SerializeField] private float attackCooldown = 0.5f;

    // Daño causado por cada ataque

    [SerializeField] private int attackDamage = 10;


    // Momento del próximo ataque permitido

    private float _nextAttackTime;


    // Referencias a los componentes

    private CharacterMotorCC _motor;
    private PlayerInput _pi;


    // Variables de simulación

    private float _tickDelta;
    private uint _sequence;

    // Datos de entrada del jugador

    public struct InputCmd : INetworkSerializable
    {
        public uint sequence;
        public Vector2 move;
        public bool jump;

        // Orden de ataque del jugador

        public bool attack;


        // Preparar los datos para enviarlos por red

        public void NetworkSerialize<T>(
            BufferSerializer<T> serializer)
            where T : IReaderWriter
        {
            serializer.SerializeValue(ref sequence);
            serializer.SerializeValue(ref move);
            serializer.SerializeValue(ref jump);
            serializer.SerializeValue(ref attack);
        }
    }

    // Estado del personaje confirmado por el servidor

    public struct Snapshot : INetworkSerializable
    {
        public uint sequence;
        public Vector3 position;
        public float velocityY;

        // Velocidad provocada por los empujones

        public Vector3 externalVelocity;


        // Preparar el estado para enviarlo por red

        public void NetworkSerialize<T>(
            BufferSerializer<T> serializer)
            where T : IReaderWriter
        {
            serializer.SerializeValue(ref sequence);
            serializer.SerializeValue(ref position);
            serializer.SerializeValue(ref velocityY);
            serializer.SerializeValue(ref externalVelocity);
        }
    }

    // Historial de comandos del jugador

    private InputCmd[] _inputBuffer;


    // Historial de estados predichos por el cliente

    private Snapshot[] _stateBuffer;


    // Cola de comandos pendientes en el servidor

    private readonly Queue<InputCmd> _serverInputs =
        new Queue<InputCmd>();


    // Historial de estados para la interpolación

    private readonly List<Snapshot> _snapshots =
        new List<Snapshot>();


    // Control de los comandos procesados

    private uint _lastProcessedSequence;
    private uint _lastReconciledSequence;


    // Control del envío de estados

    private float _snapshotTimer;

    // Posición inicial sincronizada por el servidor

    private NetworkVariable<Vector3> _spawnPosition =
        new NetworkVariable<Vector3>();

    // Obtener los componentes e inicializar los buffers

    private void Awake()
    {
        _motor = GetComponent<CharacterMotorCC>();
        _pi = GetComponent<PlayerInput>();


        // Reservar espacio para los historiales

        _inputBuffer = new InputCmd[bufferSize];
        _stateBuffer = new Snapshot[bufferSize];


        // Desactivar los controles inicialmente

        _pi.enabled = false;
    }

    // Configurar el personaje al aparecer en la red

    public override void OnNetworkSpawn()
    {
        base.OnNetworkSpawn();

        // Seleccionar la posición inicial desde el servidor

        if (IsServer)
        {
            _spawnPosition.Value = _motor.ChooseSpawnPosition(OwnerClientId);
        }


        // Aplicar la posición inicial sincronizada

        _motor.Teleport(_spawnPosition.Value);

        _motor.VelocityY = 0f;

        // Calcular la duración de cada tick

        _tickDelta = 1f / NetworkManager.NetworkConfig.TickRate;


        // Activar los controles únicamente para el propietario

        _pi.enabled = IsOwner;

        // Conectar la simulación con los ticks de red

        NetworkManager.NetworkTickSystem.Tick += OnNetworkTick;
    }
    // Desconectar la simulación al desaparecer el jugador

    public override void OnNetworkDespawn()
    {
        if (NetworkManager != null &&
            NetworkManager.NetworkTickSystem != null)
        {
            NetworkManager.NetworkTickSystem.Tick -= OnNetworkTick;
        }

        // Desactivar los controles

        _pi.enabled = false;

        base.OnNetworkDespawn();
    }

    // Ejecutar la simulación en cada tick de red

    private void OnNetworkTick()
    {
        if (!IsSpawned) return;

        // Procesar los movimientos recibidos en el servidor

        if (IsServer && !IsOwner)
        {
            ProcessServerInputs();
        }

        // Controlar la frecuencia de envío de estados

        if (IsServer)
        {
            _snapshotTimer += _tickDelta;

            float interval = 1f / Mathf.Max(1, snapshotRate);

            if (_snapshotTimer >= interval)
            {
                _snapshotTimer -= interval;

                SendSnapshot();
            }
        }

        // Obtener los controles del jugador propietario

        if (IsOwner)
        {
            // Recoger las órdenes del jugador

            InputCmd cmd = new InputCmd
            {
                sequence = ++_sequence,
                move = _motor.GetMoveInput(),
                jump = _motor.ConsumeJump(),
                attack = _motor.ConsumeAttack()
            };

            // Calcular la posición dentro del historial

            int index = (int)(cmd.sequence % (uint)bufferSize);


            // Guardar el comando del jugador

            _inputBuffer[index] = cmd;


            // Anticipar el movimiento en el cliente

            Vector3 position = _motor.SimulateTick(
                cmd.move,
                cmd.jump,
                _tickDelta
            );


            // Guardar el estado calculado

            _stateBuffer[index] = new Snapshot
            {
                sequence = cmd.sequence,
                position = position,
                velocityY = _motor.VelocityY,
                externalVelocity = _motor.ExternalVelocity
            };

            // Enviar el comando al servidor

            if (!IsServer)
            {
                SendInputRpc(cmd);
            }
            else
            {
                _lastProcessedSequence = cmd.sequence;

                // Ejecutar el ataque del Host

                if (cmd.attack)
                {
                    ProcessAttack();
                }

            }

        }

    }

    // Recibir los comandos del jugador en el servidor

    [Rpc(SendTo.Server)]
    private void SendInputRpc(InputCmd cmd)
    {
        if (!IsServer) return;


        // Descartar comandos antiguos

        if (cmd.sequence <= _lastProcessedSequence)
        {
            return;
        }


        // Guardar el comando para procesarlo

        _serverInputs.Enqueue(cmd);
    }

    // Procesar los comandos pendientes en el servidor

    // Procesar los comandos pendientes en el servidor

    private void ProcessServerInputs()
    {
        if (!IsServer) return;


        // Comprobar si existen comandos pendientes

        while (_serverInputs.Count > 0)
        {
            InputCmd cmd = _serverInputs.Dequeue();


            // Ignorar comandos ya procesados

            if (cmd.sequence <= _lastProcessedSequence)
            {
                continue;
            }


            // Limitar la dirección del movimiento

            Vector2 move = Vector2.ClampMagnitude(
                cmd.move, 1f
            );


            // Simular el movimiento en el servidor

            _motor.SimulateTick(move, cmd.jump, _tickDelta);


            // Registrar el último comando procesado

            _lastProcessedSequence = cmd.sequence;


            // Ejecutar el ataque solicitado por el cliente

            if (cmd.attack)
            {
                ProcessAttack();
            }

            // Procesar un comando por tick

            break;
        }
    
    }

    // Enviar el estado oficial del personaje

    private void SendSnapshot()
    {
        if (!IsServer) return;


        // Crear el estado confirmado por el servidor

        Snapshot snapshot = new Snapshot
        {
            sequence = _lastProcessedSequence,
            position = _motor.Position,
            velocityY = _motor.VelocityY,
            externalVelocity = _motor.ExternalVelocity
        };


        // Enviar el estado a los clientes

        ReceiveSnapshotRpc(snapshot);
    }


    // Recibir el estado enviado por el servidor

    [Rpc(SendTo.NotServer)]
    private void ReceiveSnapshotRpc(Snapshot snapshot)
    {
        // Reconciliar el movimiento del propietario

        if (IsOwner)
        {
            Reconcile(snapshot);

            return;
        }


        // Guardar los estados de los demás jugadores

        _snapshots.Add(snapshot);


        // Limitar el historial de estados

        if (_snapshots.Count > 32)
        {
            _snapshots.RemoveAt(0);
        }
    }

    // Reconciliar el movimiento con el servidor

    private void Reconcile(Snapshot snapshot)
    {

        // Ignorar estados antiguos o no válidos

        if (snapshot.sequence <= _lastReconciledSequence ||
            snapshot.sequence > _sequence)
        {
            return;
        }


        // Buscar el estado predicho correspondiente

        int index = (int)(snapshot.sequence % (uint)bufferSize);

        Snapshot predicted = _stateBuffer[index];


        // Comprobar que el estado sigue disponible

        if (predicted.sequence != snapshot.sequence)
        {
            return;
        }


        // Comprobar la diferencia de velocidad externa

        float externalError = Vector3.Distance(
            predicted.externalVelocity,
            snapshot.externalVelocity
        );

        // Calcular la diferencia de posición

        float error = Vector3.Distance(
            predicted.position,
            snapshot.position
        );

        _lastReconciledSequence = snapshot.sequence;

        // Comprobar si es necesario corregir el estado

        if (error <= reconcilePosError &&
            Mathf.Abs(predicted.velocityY - snapshot.velocityY) <= 0.1f &&
            externalError <= 0.1f)
        {
            return;
        }


        // Recuperar la posición y velocidad del servidor

        _motor.Teleport(snapshot.position);

        _motor.VelocityY = snapshot.velocityY;

        // Restaurar la velocidad externa del servidor

        _motor.ExternalVelocity = snapshot.externalVelocity;


        // Volver a simular los comandos pendientes

        ReplayInputs(snapshot.sequence);
    }

    // Volver a ejecutar los comandos pendientes

    private void ReplayInputs(uint serverSequence)
    {
        uint replayed = 0;


        // Recorrer los comandos posteriores al estado del servidor

        for (uint seq = serverSequence + 1; seq <= _sequence; seq++)
        {
            // Limitar la cantidad de comandos repetidos

            if (replayed >= maxReplay)
            {
                break;
            }


            // Recuperar el comando almacenado

            int index = (int)(seq % (uint)bufferSize);

            InputCmd cmd = _inputBuffer[index];


            // Comprobar que el comando es válido

            if (cmd.sequence != seq)
            {
                break;
            }


            // Volver a simular el movimiento

            Vector3 position = _motor.SimulateTick(
                cmd.move,
                cmd.jump,
                _tickDelta
            );


            // Actualizar el estado predicho

            _stateBuffer[index] = new Snapshot
            {
                sequence = seq,
                position = position,
                velocityY = _motor.VelocityY,
                externalVelocity = _motor.ExternalVelocity
            };


            // Incrementar el contador de comandos repetidos

            replayed++;
        }
    }

    // Actualizar el movimiento visual de los jugadores remotos

    private void Update()
    {
        if (!IsSpawned) return;


        // No interpolar al propietario ni al servidor

        if (IsOwner || IsServer) return;


        // Interpolar el movimiento remoto

        // InterpolateRemote();

        InterpolateRemote();
    }


    // Suavizar el movimiento de los jugadores remotos

    private void InterpolateRemote()
    {
        // Comprobar si existen estados recibidos

        if (_snapshots.Count == 0) return;


        // Recuperar el último estado del servidor

        Snapshot target = _snapshots[_snapshots.Count - 1];


        // Calcular el factor de suavizado

        float factor = 1f - Mathf.Exp(
            -Time.deltaTime / Mathf.Max(0.01f, interpolationDelay)
        );


        // Calcular una posición intermedia

        Vector3 position = Vector3.Lerp(
            _motor.Position,
            target.position,
            factor
        );


        // Aplicar la nueva posición

        // Aplicar la nueva posición respetando las colisiones

        _motor.MoveRemote(position);
    }

    // Procesar el ataque únicamente en el servidor

    private void ProcessAttack()
    {
        if (!IsServer) return;


        // Evitar ataques demasiado seguidos

        if (Time.time < _nextAttackTime) return;

        _nextAttackTime = Time.time + attackCooldown;


        // Buscar los jugadores conectados

        foreach (var client in NetworkManager.ConnectedClientsList)
        {
            NetworkObject player = client.PlayerObject;


            // Ignorar nuestro propio personaje

            if (player == null || player == NetworkObject)
            {
                continue;
            }


            // Obtener el motor del rival

            CharacterMotorCC rival =
                player.GetComponent<CharacterMotorCC>();

            if (rival == null) continue;


            // Calcular la dirección horizontal del empujón

            Vector3 direction = rival.Position - _motor.Position;

            direction.y = 0f;


            // Comprobar la distancia al rival

            if (direction.magnitude > attackRange)
            {
                continue;
            }


            // Aplicar la fuerza externa al rival

            rival.ApplyExternalForce(
                direction.normalized * attackForce
            );

            // Obtener el componente de vida del rival

            PlayerStats stats = player.GetComponent<PlayerStats>();


            // Aplicar el daño al jugador atacado

            if (stats != null)
            {
                stats.ServerTakeDamage(attackDamage);
            }
        }
    }
}