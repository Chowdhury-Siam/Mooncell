plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.plugin.compose")
}
android {
    namespace = "com.mooncell"
    compileSdk { version = release(37) { minorApiLevel = 2 } }
    defaultConfig {
        applicationId = "com.mooncell"
        minSdk = 26
        targetSdk = 36
        versionCode = 38
        versionName = "0.8.29"
        ndk { abiFilters += (providers.gradleProperty("browserAbi").orNull ?: "arm64-v8a") }
        testInstrumentationRunner = "androidx.test.runner.AndroidJUnitRunner"
    }
    val releaseKeystore = System.getenv("BROWSER_KEYSTORE")
    signingConfigs {
        if (!releaseKeystore.isNullOrBlank()) create("production") {
            storeFile = file(releaseKeystore)
            storePassword = System.getenv("BROWSER_KEYSTORE_PASSWORD")
            keyAlias = System.getenv("BROWSER_KEY_ALIAS")
            keyPassword = System.getenv("BROWSER_KEY_PASSWORD")
        }
    }
    buildTypes {
        release {
            if (!releaseKeystore.isNullOrBlank()) signingConfig = signingConfigs.getByName("production")
        }
    }
    buildFeatures { compose = true }
    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
    packaging { jniLibs.useLegacyPackaging = false }
}
dependencies {
    androidTestImplementation("androidx.test:runner:1.6.2")
    androidTestImplementation("androidx.test.ext:junit:1.2.1")
    androidTestImplementation("androidx.test:core:1.6.1")
    implementation("androidx.core:core-ktx:1.17.0")
    implementation("androidx.activity:activity-compose:1.11.0")
    implementation("androidx.compose.material3:material3:1.4.0")
    implementation("androidx.compose.material:material-icons-core:1.7.8")
    implementation("androidx.webkit:webkit:1.14.0")
}
