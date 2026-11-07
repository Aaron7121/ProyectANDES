using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// S0 · C3 (issue #17). Cápsula de prueba: cada jugador mueve solo la suya.
/// Autoridad del dueño (ADR-002): el cliente mueve su transform y NetworkTransform lo replica.
/// Entrada con Input System (TDD), no con el Input Manager antiguo.
/// Prueba desechable: el controlador real se hace en el S1 con sus números en un ScriptableObject.
/// </summary>
[RequireComponent(typeof(NetworkTransform))]
public class PlayerController : NetworkBehaviour
{
    [SerializeField, Tooltip("Metros por segundo")]
    float speed = 5f;

    public override void OnNetworkSpawn()
    {
        // Separa las cápsulas para que no aparezcan superpuestas.
        if (IsOwner)
            transform.position = new Vector3(Random.Range(-3f, 3f), 1f, Random.Range(-3f, 3f));
    }

    void Update()
    {
        if (!IsOwner) return;            // solo el dueño mueve su cápsula

        var kb = Keyboard.current;
        if (kb == null) return;

        Vector2 input = Vector2.zero;
        if (kb.leftArrowKey.isPressed  || kb.aKey.isPressed) input.x -= 1f;
        if (kb.rightArrowKey.isPressed || kb.dKey.isPressed) input.x += 1f;
        if (kb.downArrowKey.isPressed  || kb.sKey.isPressed) input.y -= 1f;
        if (kb.upArrowKey.isPressed    || kb.wKey.isPressed) input.y += 1f;

        // Plano horizontal (X, Z), como se moverá un personaje en 3D.
        Vector3 move = new Vector3(input.x, 0f, input.y).normalized;
        transform.position += move * speed * Time.deltaTime;
    }
}