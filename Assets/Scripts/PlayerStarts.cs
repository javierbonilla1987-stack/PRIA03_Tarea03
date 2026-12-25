using UnityEngine;
using Unity.Netcode;
using TMPro;

public class PlayerStats : NetworkBehaviour
{
    // Referencia al texto que muestra la vida

    [SerializeField] private TMP_Text healthText;


    // Vida sincronizada entre todos los jugadores

    private NetworkVariable<int> health =
        new NetworkVariable<int>(
            100,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server
        );


    // Consultar la vida actual del jugador

    public int Health => health.Value;

    // Inicializar la vida cuando aparece el jugador

    public override void OnNetworkSpawn()
    {
        health.OnValueChanged += OnHealthChanged;

        UpdateText(health.Value);
    }

    // Detectar los cambios de vida

    private void OnHealthChanged(int oldValue, int newValue)
    {
        Debug.Log($"[{name}] Vida: {oldValue} -> {newValue}");

        UpdateText(newValue);
    }

    // Mostrar la vida actual del personaje

    private void UpdateText(int value)
    {
        if (healthText != null)
        {
            healthText.text = value.ToString();
        }
    }

                // Eliminar la suscripción cuando desaparece el jugador

    public override void OnNetworkDespawn()
    {
        health.OnValueChanged -= OnHealthChanged;
    }

    // Modificar la vida únicamente desde el servidor

    public void ServerSetHealth(int value)
    {
        if (!IsServer) return;


        // Limitar la vida entre 0 y 100

        health.Value = Mathf.Clamp(value, 0, 100);
    }

    // Restar vida cuando el jugador recibe un ataque

    public void ServerTakeDamage(int damage)
    {
        if (!IsServer || damage <= 0) return;


        // Calcular la vida restante

        ServerSetHealth(health.Value - damage);
    }

            // Recuperar toda la vida del personaje

    public void ServerResetHealth()
    {
        if (!IsServer) return;


        // Restablecer la vida inicial

        health.Value = 100;
    }
}


    



