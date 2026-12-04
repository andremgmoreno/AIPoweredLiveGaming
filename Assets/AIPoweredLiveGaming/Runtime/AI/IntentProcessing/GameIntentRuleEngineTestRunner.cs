namespace AIPoweredLiveGaming
{
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Temporary optional test runner for GameIntentRuleEngine.
/// Add this component to any GameObject, then use the component context menu
/// "Run Rule Engine Self Tests". Remove it after verification if desired.
/// </summary>
public sealed class GameIntentRuleEngineTestRunner : MonoBehaviour
{
    [ContextMenu("Run Rule Engine Self Tests")]
    public void RunTests()
    {
        List<string> failures = GameIntentRuleEngine.RunSelfTests();

        if (failures.Count == 0)
        {
            Debug.Log("GAME INTENT RULE ENGINE: ALL SELF-TESTS PASSED.", this);
            return;
        }

        Debug.LogError(
            $"GAME INTENT RULE ENGINE: {failures.Count} TEST(S) FAILED:\n" +
            string.Join("\n", failures),
            this
        );
    }
}

}
