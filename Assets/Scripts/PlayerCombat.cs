using UnityEngine;

public class PlayerCombat : MonoBehaviour
{
    public float attackRadius = 1.4f;
    public int attackDamage = 1;
    public float attackCooldown = 0.25f;

    private float nextAttackTime;

    void Update()
    {
        if (GameManager.Instance == null || GameManager.Instance.IsGameFinished)
        {
            return;
        }

        if (GameManager.Instance.CurrentQuestType == QuestType.COMBAT &&
            Input.GetKeyDown(KeyCode.Space) && Time.time >= nextAttackTime)
        {
            Attack();
            nextAttackTime = Time.time + attackCooldown;
        }
    }

    private void Attack()
    {
        Collider2D[] hits = Physics2D.OverlapCircleAll(transform.position, attackRadius);
        for (int i = 0; i < hits.Length; i++)
        {
            Enemy enemy = hits[i].GetComponent<Enemy>();
            if (enemy == null) enemy = hits[i].GetComponentInParent<Enemy>();
            if (enemy != null) enemy.TakeDamage(attackDamage);
        }
    }
}
