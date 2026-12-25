using UnityEngine;
using Unity.Netcode;
using TMPro;

public class MatchTimer : NetworkBehaviour
{
    // Referencia al texto que muestra el tiempo

    [SerializeField] private TMP_Text timerText;


    // Segundos transcurridos sincronizados por red

    private NetworkVariable<int> elapsedSeconds =
        new NetworkVariable<int>(
            0,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server
        );


    // Acumulador del tiempo transcurrido

    private float timerAccumulator = 0f;

    // Inicializar el reloj al comenzar la partida

    public override void OnNetworkSpawn()
    {
        if (IsServer)
        {
            elapsedSeconds.Value = 0;
            timerAccumulator = 0f;
        }

        // Detectar los cambios del contador

        elapsedSeconds.OnValueChanged += OnTimeChanged;

        // Mostrar el tiempo actual

        UpdateTimerText(elapsedSeconds.Value);
    }

    // Contar el tiempo transcurrido

    private void Update()
    {
        // Solo el servidor controla el reloj

        if (!IsSpawned || !IsServer) return;


        // Acumular el tiempo entre fotogramas

        timerAccumulator += Time.deltaTime;


        // Incrementar el contador cada segundo

        while (timerAccumulator >= 1f)
        {
            timerAccumulator -= 1f;

            elapsedSeconds.Value++;
        }
    }

    // Detectar los cambios del tiempo sincronizado

    private void OnTimeChanged(int oldValue, int newValue)
    {
        UpdateTimerText(newValue);
    }


    // Mostrar el tiempo en minutos y segundos

    private void UpdateTimerText(int value)
    {
        int minutes = value / 60;

        int seconds = value % 60;


        if (timerText != null)
        {
            timerText.text = $"Tiempo: {minutes:00}:{seconds:00}";
        }
    }

    // Eliminar la suscripción al finalizar la partida

    public override void OnNetworkDespawn()
    {
        elapsedSeconds.OnValueChanged -= OnTimeChanged;
    }
}



