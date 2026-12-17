using UnityEngine;

public class PlayerController : MonoBehaviour
{
    public float speed = 5f;

    private Rigidbody2D body;
    private Vector2 movement;

    void Awake()
    {
        body = GetComponent<Rigidbody2D>();
        if (body == null)
        {
            body = gameObject.AddComponent<Rigidbody2D>();
            body.gravityScale = 0f;
            body.constraints = RigidbodyConstraints2D.FreezeRotation;
        }
    }

    void Update()
    {
        if (GameManager.Instance != null && GameManager.Instance.IsGameFinished)
        {
            movement = Vector2.zero;
            return;
        }

        movement = new Vector2(
            Input.GetAxisRaw("Horizontal"),
            Input.GetAxisRaw("Vertical")).normalized;
    }

    void FixedUpdate()
    {
        if (body != null && (GameManager.Instance == null || !GameManager.Instance.IsGameFinished))
        {
            body.MovePosition(body.position + movement * speed * Time.fixedDeltaTime);
        }
    }
}
