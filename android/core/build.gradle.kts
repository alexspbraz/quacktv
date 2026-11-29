import org.jetbrains.kotlin.gradle.dsl.JvmTarget

plugins { alias(libs.plugins.kotlin.jvm) }

java {
    sourceCompatibility = JavaVersion.VERSION_17
    targetCompatibility = JavaVersion.VERSION_17
}
kotlin { compilerOptions { jvmTarget.set(JvmTarget.JVM_17) } }

dependencies {
    implementation(libs.xz)
    implementation(libs.gson) // only its streaming reader
    // Android supplies both at runtime.
    compileOnly(libs.xmlpull)
    compileOnly(libs.orgjson)
    testImplementation(libs.junit)
    testImplementation(libs.kxml2)
    testImplementation(libs.orgjson)
}
