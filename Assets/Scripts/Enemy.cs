using UnityEngine;

public class Enemy : MonoBehaviour
{
    public int health = 2;
    public float moveSpeed = 1.2f;
    public int contactDamage = 10;
    public bool chasePlayer;
    public float damageCooldown = 0.8f;

    private Transform target;
    private Rigidbody2D body;
    private float nextDamageTime;
    private bool defeated;

    void Awake()
    {
        body = GetComponent<Rigidbody2D>();
    }

    public void Initialize(int hitPoints, float speed, bool chase)
    {
        health = Mathf.Max(1, hitPoints);
        moveSpeed = Mathf.Max(0.2f, speed);
        chasePlayer = chase;
        target = null;
    }

    void Update()
    {
        if (defeated || GameManager.Instance == null || GameManager.Instance.IsGameFinished)
        {
            return;
        }

        if (target == null)
        {
            var player = FindObjectOfType<PlayerController>();
            if (player != null) target = player.transform;
        }

    }

    void FixedUpdate()
    {
        if (defeated || !chasePlayer || target == null ||
            GameManager.Instance == null || GameManager.Instance.IsGameFinished)
        {
            return;
        }

        Vector2 nextPosition = Vector2.MoveTowards(
            body != null ? body.position : (Vector2)transform.position,
            target.position,
            moveSpeed * Time.fixedDeltaTime);
        if (body != null)
        {
            body.MovePosition(nextPosition);
        }
        else
        {
            transform.position = nextPosition;
        }
    }

    public void TakeDamage(int damage)
    {
        if (defeated || damage <= 0) return;

        health -= damage;
        if (health <= 0)
        {
            defeated = true;
            GameManager.Instance?.EnemyDefeated();
            Destroy(gameObject);
        }
    }

    void OnTriggerStay2D(Collider2D other)
    {
        if (defeated || !chasePlayer || Time.time < nextDamageTime || other == null)
        {
            return;
        }

        var playerHealth = other.GetComponent<PlayerHealth>();
        if (playerHealth == null) playerHealth = other.GetComponentInParent<PlayerHealth>();
        if (playerHealth == null) return;

        playerHealth.Damage(contactDamage);
        nextDamageTime = Time.time + damageCooldown;
    }
}
