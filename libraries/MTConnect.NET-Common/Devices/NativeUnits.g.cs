// Copyright (c) 2024 TrakHound Inc., All Rights Reserved.
// TrakHound Inc. licenses this file to you under the MIT license.

namespace MTConnect.Devices
{
    /// <summary>
    /// NativeUnits string constants as defined by the MTConnect Standard.
    /// </summary>
    public static class NativeUnits
    {
        /// <summary>
        /// Electric charge in ampere hour.
        /// </summary>
        public const string AMPERE_HOUR = "AMPERE_HOUR";
        
        /// <summary>
        /// Pressure in bar.
        /// </summary>
        public const string BAR = "BAR";
        
        /// <summary>
        /// Viscosity in centipoise.
        /// </summary>
        public const string CENTIPOISE = "CENTIPOISE";
        
        /// <summary>
        /// Number of occurrences of a specific event or entity per one million total occurrences
        /// </summary>
        public const string COUNT_PER_MILLION = "COUNT/MILLION";
        
        /// <summary>
        /// Number of occurrences of a specific event or entity per one trillion total occurrences
        /// </summary>
        public const string COUNT_PER_TRILLION = "COUNT/TRILLION";
        
        /// <summary>
        /// Geometric volume in cubic foot.
        /// </summary>
        public const string CUBIC_FOOT = "CUBIC_FOOT";
        
        /// <summary>
        /// Change of geometric volume in cubic foot per hour.
        /// </summary>
        public const string CUBIC_FOOT_PER_HOUR = "CUBIC_FOOT/HOUR";
        
        /// <summary>
        /// Change of geometric volume in cubic foot per minute.
        /// </summary>
        public const string CUBIC_FOOT_PER_MINUTE = "CUBIC_FOOT/MINUTE";
        
        /// <summary>
        /// Rotational velocity in degree per minute.
        /// </summary>
        public const string DEGREE_PER_MINUTE = "DEGREE/MINUTE";
        
        /// <summary>
        /// Temperature in Fahrenheit.
        /// </summary>
        public const string FAHRENHEIT = "FAHRENHEIT";
        
        /// <summary>
        /// Length in foot.
        /// </summary>
        public const string FOOT = "FOOT";
        
        /// <summary>
        /// Point in space identified by X, Y, and Z positions and represented by a space-delimited set of numbers each expressed in feet.
        /// </summary>
        public const string FOOT_3D = "FOOT_3D";
        
        /// <summary>
        /// Speed in foot per minute.
        /// </summary>
        public const string FOOT_PER_MINUTE = "FOOT/MINUTE";
        
        /// <summary>
        /// Speed in foot per second.
        /// </summary>
        public const string FOOT_PER_SECOND = "FOOT/SECOND";
        
        /// <summary>
        /// Acceleration in foot per second squared.
        /// </summary>
        public const string FOOT_PER_SECOND_SQUARED = "FOOT/SECOND^2";
        
        /// <summary>
        /// Volumetric flow in gallon per minute.
        /// </summary>
        public const string GALLON_PER_MINUTE = "GALLON/MINUTE";
        
        /// <summary>
        /// Acceleration relative to earth's gravity given in meter per second squared.> Note 1 to entry: At different points on Earth's surface, the free-fall acceleration ranges from 9.764 to 9.834 m/s2 (Wikipedia: Gravitational Acceleration). The constant can be customized depending on the location in the universe.> Note 2 to entry: In the standard, it is assumed that Earth's average value of gravitational acceleration is 9.90665 m/s2.
        /// </summary>
        public const string GRAVITATIONAL_ACCELERATION = "GRAVITATIONAL_ACCELERATION";
        
        /// <summary>
        /// `MASS` times `GRAVITATIONAL_ACCELERATION`  (g).
        /// </summary>
        public const string GRAVITATIONAL_FORCE = "GRAVITATIONAL_FORCE";
        
        /// <summary>
        /// Time in hour.
        /// </summary>
        public const string HOUR = "HOUR";
        
        /// <summary>
        /// Length in inch.
        /// </summary>
        public const string INCH = "INCH";
        
        /// <summary>
        /// Point in space identified by X, Y, and Z positions and represented by a space-delimited set of numbers each expressed in inches.
        /// </summary>
        public const string INCH_3D = "INCH_3D";
        
        /// <summary>
        /// Torque in inch pound.
        /// </summary>
        public const string INCH_POUND = "INCH_POUND";
        
        /// <summary>
        /// Speed in inch per minute.
        /// </summary>
        public const string INCH_PER_MINUTE = "INCH/MINUTE";
        
        /// <summary>
        /// Feedrate per revolution in inch per revolution.
        /// </summary>
        public const string INCH_PER_REVOLUTION = "INCH/REVOLUTION";
        
        /// <summary>
        /// Speed in inch per second.
        /// </summary>
        public const string INCH_PER_SECOND = "INCH/SECOND";
        
        /// <summary>
        /// Acceleration in inch per second squared.
        /// </summary>
        public const string INCH_PER_SECOND_SQUARED = "INCH/SECOND^2";
        
        /// <summary>
        /// Temperature in Kelvin.
        /// </summary>
        public const string KELVIN = "KELVIN";
        
        /// <summary>
        /// Power in kilowatt.
        /// </summary>
        public const string KILOWATT = "KILOWATT";
        
        /// <summary>
        /// Energy in kilowatt-hour.
        /// </summary>
        public const string KILOWATT_HOUR = "KILOWATT_HOUR";
        
        /// <summary>
        /// Volumetric flow in liter per minute.
        /// </summary>
        public const string LITER_PER_MINUTE = "LITER/MINUTE";
        
        /// <summary>
        /// Length in micrometer.
        /// </summary>
        public const string MICROMETER = "MICROMETER";
        
        /// <summary>
        /// Pressure in microtorr.
        /// </summary>
        public const string MICROTORR = "MICROTORR";
        
        /// <summary>
        /// Pressure in millimeter of mercury (mmHg).
        /// </summary>
        public const string MILLIMETER_MERCURY = "MILLIMETER_MERCURY";
        
        /// <summary>
        /// Speed in millimeter per minute.
        /// </summary>
        public const string MILLIMETER_PER_MINUTE = "MILLIMETER/MINUTE";
        
        /// <summary>
        /// Time in minute.
        /// </summary>
        public const string MINUTE = "MINUTE";
        
        /// <summary>
        /// Unsupported unit.
        /// </summary>
        public const string OTHER = "OTHER";
        
        /// <summary>
        /// Pressurization rate in pascal per minute.
        /// </summary>
        public const string PASCAL_PER_MINUTE = "PASCAL/MINUTE";
        
        /// <summary>
        /// Mass in pound.
        /// </summary>
        public const string POUND = "POUND";
        
        /// <summary>
        /// Pressure in pound per square inch (PSI).
        /// </summary>
        public const string POUND_PER_INCH_SQUARED = "POUND/INCH^2";
        
        /// <summary>
        /// Angle in radian.
        /// </summary>
        public const string RADIAN = "RADIAN";
        
        /// <summary>
        /// Angular velocity in radian per minute.
        /// </summary>
        public const string RADIAN_PER_MINUTE = "RADIAN/MINUTE";
        
        /// <summary>
        /// Angular velocity in radian per second.
        /// </summary>
        public const string RADIAN_PER_SECOND = "RADIAN/SECOND";
        
        /// <summary>
        /// Angular acceleration in radian per second squared.
        /// </summary>
        public const string RADIAN_PER_SECOND_SQUARED = "RADIAN/SECOND^2";
        
        /// <summary>
        /// Temperature in Rankine.
        /// </summary>
        public const string RANKINE = "RANKINE";
        
        /// <summary>
        /// Geometric area in inch squared.
        /// </summary>
        public const string SQUARE_INCH = "SQUARE_INCH";
        
        /// <summary>
        /// Pressure in torr.
        /// </summary>
        public const string TORR = "TORR";
    }
}