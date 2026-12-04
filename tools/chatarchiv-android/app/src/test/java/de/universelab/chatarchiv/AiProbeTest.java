package de.universelab.chatarchiv;

import com.google.mlkit.genai.common.FeatureStatus;
import org.junit.Test;
import static org.junit.Assert.*;

public class AiProbeTest {
    @Test public void onlyAvailableStatusAllowsInference() {
        assertNull(AiProbeActivity.statusBarrier(FeatureStatus.AVAILABLE));
        assertTrue(AiProbeActivity.statusBarrier(FeatureStatus.UNAVAILABLE).contains("nicht verfügbar"));
        assertTrue(AiProbeActivity.statusBarrier(FeatureStatus.DOWNLOADABLE).contains("zum Download"));
        assertTrue(AiProbeActivity.statusBarrier(FeatureStatus.DOWNLOADING).contains("läuft"));
        assertTrue(AiProbeActivity.statusBarrier(77).contains("77"));
    }
}
