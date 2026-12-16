package io.github.opentabletartist.android.input

import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class CoordinateMapperAndAreaTest {

    @Test
    fun customActiveAreaSubRectangleMapsNormalizedSpanToFullVirtualBounds() {
        val mapper = CoordinateMapper(
            tabletMaxX = 44199,
            tabletMaxY = 27599,
            screenWidth = 1920,
            screenHeight = 1200
        )
        val area = ActiveAreaConfig(leftFrac = 0.25f, topFrac = 0.25f, widthFrac = 0.5f, heightFrac = 0.5f)

        val topLeft = mapper.mapToVirtualTablet(
            rawX = (44199 * 0.25f).toInt(),
            rawY = (27599 * 0.25f).toInt(),
            tiltX = 0,
            tiltY = 0,
            inRange = true,
            activeArea = area,
            mode = CoordinateMapper.Mode.ABSOLUTE,
            sensitivity = 1f,
            rotationDegrees = 0
        )
        val bottomRight = mapper.mapToVirtualTablet(
            rawX = (44199 * 0.75f).toInt(),
            rawY = (27599 * 0.75f).toInt(),
            tiltX = 0,
            tiltY = 0,
            inRange = true,
            activeArea = area,
            mode = CoordinateMapper.Mode.ABSOLUTE,
            sensitivity = 1f,
            rotationDegrees = 0
        )

        assertTrue(topLeft.x <= 5)
        assertTrue(topLeft.y <= 5)
        assertTrue(bottomRight.x >= 44194)
        assertTrue(bottomRight.y >= 27594)
    }

    @Test
    fun matchScreenAspectForPortraitCropsWidthOnLandscapeTablet() {
        val portraitArea = ActiveAreaConfig.matchScreenAspect(
            tabletWidthMm = 279.4f,
            tabletHeightMm = 174.6f,
            screenWidthPx = 1080,
            screenHeightPx = 2400,
            rotationDegrees = 0
        )
        assertEquals(1.0f, portraitArea.heightFrac, 0.01f)
        assertTrue("Portrait area should narrow widthFrac", portraitArea.widthFrac < 0.5f)
        assertEquals((1f - portraitArea.widthFrac) / 2f, portraitArea.leftFrac, 0.01f)
    }

    @Test
    fun leftHanded180FlipsCoordinatesAndTilt() {
        val mapper = CoordinateMapper(1000, 1000, 1000, 1000)
        val pt = mapper.mapToVirtualTablet(
            rawX = 200,
            rawY = 300,
            tiltX = 12,
            tiltY = -18,
            inRange = true,
            activeArea = ActiveAreaConfig.FULL,
            mode = CoordinateMapper.Mode.ABSOLUTE,
            sensitivity = 1f,
            rotationDegrees = 180
        )
        assertEquals(800, pt.x)
        assertEquals(700, pt.y)
        assertEquals(-12, pt.tiltX)
        assertEquals(18, pt.tiltY)
    }
}
