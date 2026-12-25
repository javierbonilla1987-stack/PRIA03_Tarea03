using UnityEngine;
using UnityEngine.InputSystem;

// Evitar que el componente se añada varias veces

[DisallowMultipleComponent]

// Componentes necesarios para el movimiento

[RequireComponent(typeof(CharacterController))]
[RequireComponent(typeof(PlayerInput))]

public sealed class CharacterMotorCC : MonoBehaviour
{
    // Configuración del punto de aparición

    [Header("Punto de aparición")]
    [SerializeField] private Transform spawnRoot;
    [SerializeField] private Vector3 fallbackSpawnOffset = Vector3.up;


    // Configuración del movimiento horizontal

    [Header("Movimiento horizontal")]
    [SerializeField] private float speed = 6f;
    [SerializeField] private float deadZone = 0.12f;


    // Configuración del movimiento vertical

    [Header("Movimiento vertical")]
    [SerializeField] private float gravity = -25f;
    [SerializeField] private float jumpHeight = 1.5f;
    [SerializeField] private float maxFallSpeed = 35f;
    [SerializeField] private float groundedStickDown = 2f;


    // Referencias a los componentes

    private CharacterController _cc;
    private PlayerInput _pi;


    // Variables internas del movimiento

    private Vector2 _moveInput;
    private bool _jumpPressed;

    // Registrar la pulsación del botón de ataque

    private bool _attackPressed;
    private Vector3 externalVelocity;

    private float _velY;
    private Transform[] spawnPoints;

    // Obtener la posición actual del personaje

    public Vector3 Position => transform.position;


    // Consultar y modificar la velocidad vertical

    public float VelocityY
    {
        get => _velY;
        set => _velY = value;
    }

    // Obtener y modificar la velocidad externa

    public Vector3 ExternalVelocity
    {
        get => externalVelocity;

        set => externalVelocity = value;
    }

    // Comprobar si el personaje está tocando el suelo

    public bool IsGrounded =>
        _cc != null && _cc.enabled && _cc.isGrounded;

    // Obtener los componentes del personaje

    private void Awake()
    {
        _cc = GetComponent<CharacterController>();
        _pi = GetComponent<PlayerInput>();

        // Buscar los puntos de aparición

        CacheSpawnPoints();

    }

    // Recibir la dirección del movimiento

    public void OnMove(InputValue value)
    {
        _moveInput = value.Get<Vector2>();
    }


    // Registrar la pulsación de salto

    public void OnJump(InputValue value)
    {
        if (value.isPressed)
        {
            _jumpPressed = true;
        }
    }

    // Detectar la pulsación del botón de ataque

    public void OnAttack(InputValue value)
    {
        if (value.isPressed)
        {
            _attackPressed = true;
        }
    }

    // Buscar y almacenar los puntos de aparición

    private void CacheSpawnPoints()
    {
        // Buscar el contenedor de puntos de aparición

        if (spawnRoot == null)
        {
            GameObject root = GameObject.Find("SpawnPoints");

            if (root != null)
            {
                spawnRoot = root.transform;
            }
        }


        // Comprobar que existe el contenedor

        if (spawnRoot == null)
        {
            Debug.LogWarning("No se encontró SpawnPoints");

            return;
        }


        // Crear una lista de puntos de aparición

        System.Collections.Generic.List<Transform> list =
            new System.Collections.Generic.List<Transform>();


        // Recorrer los objetos hijos

        for (int i = 0; i < spawnRoot.childCount; i++)
        {
            Transform child = spawnRoot.GetChild(i);

            if (child.CompareTag("Spawn"))
            {
                list.Add(child);
            }
        }


        // Guardar los puntos encontrados

        spawnPoints = list.ToArray();
    }
    // Simular el movimiento durante un tick

    public Vector3 SimulateTick(Vector2 move, bool jump, float dt)
    {
        // Aplicar la zona muerta del movimiento

        Vector2 m = NormalizeInput(move);


        // Convertir la entrada en una dirección 3D

        Vector3 dir = new Vector3(m.x, 0f, m.y);

        if (dir.sqrMagnitude > 1f)
        {
            dir.Normalize();
        }


        // Comprobar el contacto con el suelo

        bool grounded = IsGrounded;

        if (grounded && _velY < 0f)
        {
            _velY = -groundedStickDown;
        }


        // Calcular la velocidad del salto

        if (jump && grounded)
        {
            float g = Mathf.Abs(gravity);

            _velY = Mathf.Sqrt(2f * g * jumpHeight);
        }


        // Aplicar la gravedad

        _velY += gravity * dt;

        _velY = Mathf.Max(_velY, -maxFallSpeed);


        // Calcular el desplazamiento total

        Vector3 delta = (dir * speed +
                         Vector3.up * _velY +
                         externalVelocity) * dt;


        // Mover al personaje

        if (_cc != null && _cc.enabled)
        {
            _cc.Move(delta);
        }
        // Reducir progresivamente la fuerza externa

        externalVelocity = Vector3.Lerp(
            externalVelocity,
            Vector3.zero,
            Mathf.Clamp01(5f * dt)
        );

        // Devolver la posición resultante

        return transform.position;
    }


    // Normalizar la entrada del movimiento

    private Vector2 NormalizeInput(Vector2 move)
    {
        if (move.magnitude < deadZone)
        {
            return Vector2.zero;
        }

        return Vector2.ClampMagnitude(move, 1f);
    }
    // Obtener la dirección del movimiento

    public Vector2 GetMoveInput()
    {
        return _moveInput;
    }


    // Obtener y consumir la pulsación de salto

    public bool ConsumeJump()
    {
        bool jump = _jumpPressed;

        _jumpPressed = false;

        return jump;
    }

    // Recuperar y reiniciar la orden de ataque

    public bool ConsumeAttack()
    {
        // Guardar el estado del botón de ataque

        bool attack = _attackPressed;


        // Reiniciar la pulsación

        _attackPressed = false;


        // Devolver la orden de ataque

        return attack;
    }

    // Cambiar la posición del personaje instantáneamente

    public void Teleport(Vector3 pos)
    {
        bool wasEnabled = _cc != null && _cc.enabled;


        // Desactivar temporalmente el controlador

        if (_cc != null)
        {
            _cc.enabled = false;
        }


        // Aplicar la nueva posición

        transform.position = pos;


        // Recuperar el estado anterior del controlador

        if (_cc != null)
        {
            _cc.enabled = wasEnabled;
        }
    }


    // Desplazar al jugador remoto respetando las colisiones

    public void MoveRemote(Vector3 position)
    {
        if (_cc != null && _cc.enabled)
        {
            // Calcular la distancia hasta la posición recibida

            Vector3 delta = position - transform.position;


            // Aplicar el desplazamiento con colisiones

            _cc.Move(delta);
        }
     }

    // Detectar las colisiones del personaje

    private void OnControllerColliderHit(ControllerColliderHit hit)
    {
        // Mostrar únicamente las colisiones con otros jugadores

        if (hit.collider.GetComponent<CharacterMotorCC>() != null)
        {
            Debug.Log("Colisión con: " + hit.gameObject.name);
        }
    }

    // Seleccionar un punto de aparición según el jugador

    public Vector3 ChooseSpawnPosition(ulong clientId)
    {
        // Comprobar si existen puntos disponibles

        if (spawnPoints != null && spawnPoints.Length > 0)
        {
            // Asignar un punto según el identificador del jugador

            int index = (int)(clientId % (ulong)spawnPoints.Length);

            return spawnPoints[index].position;
        }


        // Posición alternativa si no existen puntos

        return transform.position + fallbackSpawnOffset;

    }
    // Aplicar una fuerza externa al personaje

    public void ApplyExternalForce(Vector3 force)
    {
        externalVelocity += force;
    }
}
 
